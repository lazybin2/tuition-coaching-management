namespace TuitionCoaching.Infrastructure.Operations;

public class CleanupSettings
{
    public const string SectionName = "Cleanup";

    public bool Enabled { get; set; } = true;

    // Hour of the day in Bangladesh time (0 to 23)
    public int RunHour { get; set; } = 3;

    // Too-small values are raised, so a typing mistake can never wipe recent data
    public int RefreshTokenDays { get; set; } = 30;
    public int NotificationDays { get; set; } = 90;
    public int InboxDays { get; set; } = 120;
    public int AuditDays { get; set; } = 1095;
    public int PendingPaymentDays { get; set; } = 3;
    public int DeviceDays { get; set; } = 90;
}