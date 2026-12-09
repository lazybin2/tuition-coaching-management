using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Infrastructure.Engagement;

public record UserRow(Guid Id, string? Email, bool EmailConfirmed);

// Delivers a PLATFORM announcement to a group of users. It never saves: the caller saves.
// Used by the request (named users) and by the background job (everyone, or by account type).
public class AnnouncementDelivery
{
    private readonly InboxWriter _inbox;

    public AnnouncementDelivery(InboxWriter inbox) => _inbox = inbox;

    public async Task<(int InApp, int Email)> DeliverAsync(
        Announcement a, IReadOnlyList<UserRow> users, CancellationToken ct)
    {
        var inApp = 0;
        var mail = 0;

        if (a.SendInApp)
        {
            inApp = await _inbox.AddAsync(
                users.Select(u => u.Id), InboxType.PlatformNotice, a.Title, a.Body,
                $"ann:{a.Id:N}", null, null, null, a.IsImportant, ct);
        }

        if (a.SendEmail)
        {
            // Only verified addresses
            var targets = users
                .Where(u => u.EmailConfirmed && !string.IsNullOrWhiteSpace(u.Email))
                .Select(u => new EmailTarget(u.Email!, $"ann:{a.Id:N}:{u.Id:N}", null, u.Id))
                .ToList();

            var (subject, body) = AnnouncementTemplates.Platform(a.Title, a.Body);

            mail = await _inbox.AddEmailsAsync(
                targets, NotificationType.Announcement, subject, body, SystemTenant.Id, a.IsImportant, ct);
        }

        return (inApp, mail);
    }
}