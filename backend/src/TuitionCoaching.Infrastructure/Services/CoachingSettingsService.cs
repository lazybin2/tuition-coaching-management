using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Coaching;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class CoachingSettingsService : ICoachingSettingsService
{
    private const int MaxFamilies = 100;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public CoachingSettingsService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<CoachingSettingsDto>> GetAsync(CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<CoachingSettingsDto>();

        var percent = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == orgId)
            .Select(o => o.SiblingDiscountPercent)
            .FirstOrDefaultAsync(ct);

        return Result<CoachingSettingsDto>.Success(new CoachingSettingsDto(percent));
    }

    public async Task<Result<CoachingSettingsDto>> UpdateAsync(UpdateCoachingSettingsRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<CoachingSettingsDto>();

        var organization = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == orgId, ct);
        if (organization is null) return Failures.NotFound<CoachingSettingsDto>("Institution");

        // Fees that already exist keep their discount. Only new fees use the new percentage.
        organization.SiblingDiscountPercent = request.SiblingDiscountPercent;
        await _db.SaveChangesAsync(ct);

        return Result<CoachingSettingsDto>.Success(new CoachingSettingsDto(organization.SiblingDiscountPercent));
    }

    public async Task<Result<IReadOnlyList<FamilyDto>>> ListFamiliesAsync(CancellationToken ct)
    {
        // Tenant filter is automatic
        var students = await _db.Students.AsNoTracking()
            .Where(s => s.IsActive && s.GuardianPhone != "")
            .Select(s => new { s.Id, s.Name, s.ClassName, s.GuardianPhone, s.GuardianName, s.AdmissionDate })
            .Take(5000)
            .ToListAsync(ct);

        IReadOnlyList<FamilyDto> families = students
            .GroupBy(s => s.GuardianPhone)
            .Where(g => g.Count() >= 2)
            .OrderBy(g => g.First().GuardianName)
            .Take(MaxFamilies)
            .Select(g => new FamilyDto(
                g.Key,
                g.First().GuardianName,
                g.OrderBy(s => s.AdmissionDate).ThenBy(s => s.Id)
                    .Select((s, index) => new FamilyStudentDto(s.Id, s.Name, s.ClassName, s.AdmissionDate, index > 0))
                    .ToList()))
            .ToList();

        return Result<IReadOnlyList<FamilyDto>>.Success(families);
    }
}