namespace TuitionCoaching.Application.Common;

public static class BdTime
{
    // Bangladesh time is UTC+6 (no daylight saving)
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
}