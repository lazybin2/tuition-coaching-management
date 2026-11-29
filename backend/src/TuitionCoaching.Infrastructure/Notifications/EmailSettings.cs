namespace TuitionCoaching.Infrastructure.Notifications;

public class EmailSettings
{
    public const string SectionName = "Email";

    public string Host { get; set; } = string.Empty;

    // 587 = STARTTLS (Gmail, Brevo), 465 = SSL
    public int Port { get; set; } = 587;

    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "Tuition Coaching";
}