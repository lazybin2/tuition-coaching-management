using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Cycles;

// Pure rules, no database. Easy to read and to test.
public static class CycleRules
{
    private static readonly Dictionary<string, DayOfWeek> Days = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sat"] = DayOfWeek.Saturday,
        ["Sun"] = DayOfWeek.Sunday,
        ["Mon"] = DayOfWeek.Monday,
        ["Tue"] = DayOfWeek.Tuesday,
        ["Wed"] = DayOfWeek.Wednesday,
        ["Thu"] = DayOfWeek.Thursday,
        ["Fri"] = DayOfWeek.Friday
    };

    // 15 Jan -> 14 Feb. When the next month has no such date (31 Jan), the cycle ends on the
    // last day of that month (28 Feb). The next cycle always starts the day after.
    public static DateOnly MonthlyEnd(DateOnly start)
    {
        var next = start.AddMonths(1); // AddMonths clamps to the last day of a shorter month
        return next.Day != start.Day ? next : next.AddDays(-1);
    }

    public static bool IsCounted(DayKind kind, bool countStudentAbsent) => kind switch
    {
        DayKind.Taught => true,
        DayKind.Makeup => true,
        DayKind.StudentAbsent => countStudentAbsent,
        _ => false
    };

    public static HashSet<DayOfWeek> ParseWeekDays(string? weekDays)
    {
        var set = new HashSet<DayOfWeek>();
        if (string.IsNullOrWhiteSpace(weekDays)) return set;

        foreach (var part in weekDays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Days.TryGetValue(part, out var day)) set.Add(day);
        }

        return set;
    }

    // How many planned class days fall inside a cycle
    public static int ScheduledDays(DateOnly start, DateOnly end, HashSet<DayOfWeek> weekDays)
    {
        var count = 0;
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            if (weekDays.Contains(d.DayOfWeek)) count++;
        }

        return count;
    }
}