using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

// Children of one guardian are found by the same GuardianPhone. The child who joined first pays in
// full, the others get the percentage the owner set. It works with and without a logged-in user
// (fee generation and the background job), so queries bypass the tenant filter by organization.
public class SiblingDiscountCalculator
{
    private readonly AppDbContext _db;

    public SiblingDiscountCalculator(AppDbContext db) => _db = db;

    // student id -> percent (only students who get a discount are in the result)
    public async Task<Dictionary<Guid, decimal>> PercentsAsync(
        Guid orgId, IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        var result = new Dictionary<Guid, decimal>();
        if (orgId == Guid.Empty || studentIds.Count == 0) return result;

        var percent = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == orgId)
            .Select(o => o.SiblingDiscountPercent)
            .FirstOrDefaultAsync(ct);

        if (percent <= 0) return result;

        var ids = studentIds.Distinct().ToList();

        var phones = (await _db.Students.IgnoreQueryFilters().AsNoTracking()
                .Where(s => s.OrganizationId == orgId && ids.Contains(s.Id))
                .Select(s => s.GuardianPhone)
                .Distinct()
                .ToListAsync(ct))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();

        if (phones.Count == 0) return result;

        var family = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.OrganizationId == orgId && s.IsActive && phones.Contains(s.GuardianPhone))
            .Select(s => new { s.Id, s.GuardianPhone, s.AdmissionDate })
            .ToListAsync(ct);

        var wanted = ids.ToHashSet();

        foreach (var group in family.GroupBy(f => f.GuardianPhone))
        {
            // The first child pays in full
            foreach (var child in group.OrderBy(c => c.AdmissionDate).ThenBy(c => c.Id).Skip(1))
            {
                if (wanted.Contains(child.Id)) result[child.Id] = percent;
            }
        }

        return result;
    }

    // The discount amount of one fee
    public static decimal Part(IReadOnlyDictionary<Guid, decimal> percents, Guid studentId, decimal amount)
        => percents.TryGetValue(studentId, out var p) ? Math.Round(amount * p / 100m, 2) : 0m;
}