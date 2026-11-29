using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Insights;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

// Rule-based dropout risk score (0 to 100). It needs no extra table and no machine learning.
//
//   Attendance in the last 30 days : up to 40 points
//   Overdue unpaid fees            : up to 30 points (not shown to teachers)
//   Recent exam marks and trend    : up to 30 points
//
//   60 or more = High, 30 to 59 = Medium, below 30 = Low
public class InsightService : IInsightService
{
    private const int MaxStudents = 2000;
    private const int MaxResults = 100;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public InsightService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<IReadOnlyList<DropoutRiskItem>>> GetDropoutRiskAsync(RiskLevel minLevel, CancellationToken ct)
    {
        var isTeacher = _currentUser.Role == nameof(UserRole.Teacher);
        Guid? teacherId = null;

        if (isTeacher)
        {
            if (_currentUser.UserId is not { } uid) return Failures.Forbidden<IReadOnlyList<DropoutRiskItem>>();
            teacherId = uid;
        }

        var today = BdTime.Today;

        // Students in scope: active students with an active enrollment in an active batch
        var enrollments = _db.Enrollments.AsNoTracking()
            .Where(e => e.IsActive && e.Student.IsActive && e.Batch.IsActive);

        if (teacherId is { } t0) enrollments = enrollments.Where(e => e.Batch.TeacherId == t0);

        var students = await enrollments
            .Select(e => new { e.StudentId, e.Student.Name, e.Student.GuardianPhone })
            .Distinct()
            .Take(MaxStudents)
            .ToListAsync(ct);

        if (students.Count == 0)
            return Result<IReadOnlyList<DropoutRiskItem>>.Success(Array.Empty<DropoutRiskItem>());

        var ids = students.Select(s => s.StudentId).ToList();

        // ---- 1) Attendance of the last 30 days (one grouped query) ----
        var since = today.AddDays(-30);
        var attendanceQuery = _db.Attendances.AsNoTracking()
            .Where(a => ids.Contains(a.StudentId) && a.ClassSession.Date >= since);

        if (teacherId is { } t1) attendanceQuery = attendanceQuery.Where(a => a.ClassSession.Batch.TeacherId == t1);

        var attendance = (await attendanceQuery
                .GroupBy(a => a.StudentId)
                .Select(g => new
                {
                    StudentId = g.Key,
                    Total = g.Count(),
                    Absent = g.Count(x => x.Status == AttendanceStatus.Absent)
                })
                .ToListAsync(ct))
            .ToDictionary(x => x.StudentId);

        // ---- 2) Overdue fees (Owner only: teachers must not see money details) ----
        var overdue = new Dictionary<Guid, int>();

        if (!isTeacher)
        {
            var rows = await _db.Fees.AsNoTracking()
                .Where(f => f.DueDate < today && ids.Contains(f.Enrollment.StudentId))
                .Select(f => new
                {
                    StudentId = f.Enrollment.StudentId,
                    Balance = f.Amount - f.Discount - f.Payments.Sum(p => p.Amount)
                })
                .Where(x => x.Balance > 0)
                .ToListAsync(ct);

            overdue = rows.GroupBy(r => r.StudentId).ToDictionary(g => g.Key, g => g.Count());
        }

        // ---- 3) Exam percentages of the last 180 days ----
        var examSince = today.AddDays(-180);
        var examQuery = _db.ExamResults.AsNoTracking()
            .Where(r => ids.Contains(r.StudentId) && r.Exam.Date >= examSince && r.Exam.TotalMarks > 0);

        if (teacherId is { } t2) examQuery = examQuery.Where(r => r.Exam.Batch.TeacherId == t2);

        var examRows = await examQuery
            .Select(r => new { r.StudentId, r.Exam.Date, Percent = r.Marks / r.Exam.TotalMarks * 100m })
            .ToListAsync(ct);

        var exams = examRows
            .GroupBy(r => r.StudentId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Date).Take(3).Select(x => x.Percent).ToList());

        // ---- Score every student ----
        var items = new List<DropoutRiskItem>();

        foreach (var s in students)
        {
            var score = 0;
            var reasons = new List<string>();

            if (attendance.TryGetValue(s.StudentId, out var a) && a.Total >= 3)
            {
                // Late counts as present
                var rate = (a.Total - a.Absent) * 100m / a.Total;

                if (rate < 60) { score += 40; reasons.Add($"গত ৩০ দিনে উপস্থিতি মাত্র {rate:0}%"); }
                else if (rate < 75) { score += 25; reasons.Add($"গত ৩০ দিনে উপস্থিতি {rate:0}%"); }
                else if (rate < 85) { score += 10; reasons.Add($"গত ৩০ দিনে উপস্থিতি {rate:0}%"); }
            }

            if (overdue.TryGetValue(s.StudentId, out var months))
            {
                if (months >= 2) { score += 30; reasons.Add($"{months} মাসের ফি বাকি"); }
                else { score += 15; reasons.Add("১ মাসের ফি বাকি"); }
            }

            if (exams.TryGetValue(s.StudentId, out var recent) && recent.Count > 0)
            {
                var average = recent.Average();

                if (average < 40) { score += 20; reasons.Add($"সাম্প্রতিক পরীক্ষার গড় নম্বর {average:0}%"); }
                else if (average < 55) { score += 10; reasons.Add($"সাম্প্রতিক পরীক্ষার গড় নম্বর {average:0}%"); }

                // recent[0] is the latest exam, the last item is the oldest of the three
                if (recent.Count >= 2 && recent[0] <= recent[^1] - 15)
                {
                    score += 10;
                    reasons.Add("পরীক্ষার ফল ক্রমাগত খারাপ হচ্ছে");
                }
            }

            var level = score >= 60 ? RiskLevel.High : score >= 30 ? RiskLevel.Medium : RiskLevel.Low;
            if (level < minLevel) continue;

            items.Add(new DropoutRiskItem(s.StudentId, s.Name, s.GuardianPhone, score, level, reasons));
        }

        IReadOnlyList<DropoutRiskItem> result = items
            .OrderByDescending(i => i.Score).ThenBy(i => i.StudentName)
            .Take(MaxResults)
            .ToList();

        return Result<IReadOnlyList<DropoutRiskItem>>.Success(result);
    }
}