using TuitionCoaching.Domain.Common;

namespace TuitionCoaching.Domain.Entities;

public class Exam : TenantEntity
{
    public Guid BatchId { get; set; }
    public Batch Batch { get; set; } = null!;

    public string Title { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public decimal TotalMarks { get; set; }
        // ---------- Schedule (Step 18). StartTime null = an old exam without a schedule ----------

    // Bangladesh time
    public TimeOnly? StartTime { get; set; }
    public int? DurationMinutes { get; set; }
    public string? Subject { get; set; }

    // The topics, written by the teacher
    public string? Syllabus { get; set; }
    public string? Location { get; set; }

    public bool IsCancelled { get; set; }

    // Increases with every change. Messages use it as a key, so a changed exam notifies again.
    public int ScheduleVersion { get; set; }

    // Set (atomically) when the reminder was sent. Null = not sent yet.
    public DateTime? DayReminderSentAt { get; set; }
    public DateTime? HourReminderSentAt { get; set; }

    public ICollection<ExamTopic> Topics { get; set; } = new List<ExamTopic>();
    public ICollection<ExamResult> Results { get; set; } = new List<ExamResult>();
}

// Optional split of an exam into topics (for example Algebra 20, Geometry 30)
public class ExamTopic : TenantEntity
{
    public Guid ExamId { get; set; }
    public Exam Exam { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    public decimal MaxMarks { get; set; }
}

public class ExamResult : TenantEntity
{
    public Guid ExamId { get; set; }
    public Exam Exam { get; set; } = null!;

    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;

    // Total marks. When the exam has topics this is the sum of the topic marks.
    public decimal Marks { get; set; }

    public ICollection<ExamTopicMark> TopicMarks { get; set; } = new List<ExamTopicMark>();
}

public class ExamTopicMark : TenantEntity
{
    public Guid ExamResultId { get; set; }
    public ExamResult ExamResult { get; set; } = null!;

    public Guid ExamTopicId { get; set; }
    public ExamTopic ExamTopic { get; set; } = null!;

    public decimal Marks { get; set; }
}