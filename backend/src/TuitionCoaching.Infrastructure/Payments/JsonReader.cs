using System.Globalization;
using System.Text.Json;

namespace TuitionCoaching.Infrastructure.Payments;

internal static class JsonReader
{
    // Reads a string or number property as text. Gateways are inconsistent about types.
    public static string? Str(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out var value)) return null;

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    public static bool TryToMinor(string? value, out long minor)
    {
        minor = 0;
        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)) return false;

        minor = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
        return true;
    }
}