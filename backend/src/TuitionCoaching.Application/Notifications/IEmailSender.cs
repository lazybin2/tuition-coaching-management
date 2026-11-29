namespace TuitionCoaching.Application.Notifications;

public interface IEmailSender
{
    bool IsConfigured { get; }

    // Throws when sending fails, so the worker can retry
    Task SendAsync(string to, string subject, string body, CancellationToken ct);
}