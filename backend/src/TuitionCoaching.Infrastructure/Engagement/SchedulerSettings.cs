namespace TuitionCoaching.Infrastructure.Engagement;

public class SchedulerSettings
{
    public const string SectionName = "Scheduler";

    public bool Enabled { get; set; } = true;

    // A finished Day Count cycle waits this long before the fee is created, so a wrong tap can be undone.
    // Use 0 while testing and 10 in production.
    public int UndoGraceMinutes { get; set; } = 10;

    // The fee of a cycle is due this many days after the cycle ends
    public int CycleFeeDueDays { get; set; } = 5;

    public int TickSeconds { get; set; } = 60;
}