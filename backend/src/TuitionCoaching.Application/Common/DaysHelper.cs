namespace TuitionCoaching.Application.Common;

public static class DaysHelper
{
    private static readonly string[] Order = { "Sat", "Sun", "Mon", "Tue", "Wed", "Thu", "Fri" };

    // Accepts "mon, sat,WED" and returns "Sat,Mon,Wed"
    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var parts = input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var selected = new HashSet<string>();

        foreach (var part in parts)
        {
            var match = Order.FirstOrDefault(d => d.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (match is null) return false;
            selected.Add(match);
        }

        if (selected.Count == 0) return false;

        normalized = string.Join(",", Order.Where(selected.Contains));
        return true;
    }
}