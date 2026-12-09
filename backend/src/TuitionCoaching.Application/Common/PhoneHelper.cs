using System.Text.RegularExpressions;

namespace TuitionCoaching.Application.Common;

public static class PhoneHelper
{
    // Compiled once and reused for every request
    private static readonly Regex PhonePattern = new(@"^\+?\d{7,15}$", RegexOptions.Compiled);

    // Converts +8801712345678 and 8801712345678 to 01712345678. An empty phone stays empty.
    public static string Normalize(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return string.Empty;

        var cleaned = new string(phone.Where(c => char.IsDigit(c) || c == '+').ToArray());

        if (cleaned.StartsWith("+880")) return "0" + cleaned[4..];
        if (cleaned.StartsWith("880")) return "0" + cleaned[3..];
        return cleaned;
    }

    public static bool IsValid(string? phone)
        => !string.IsNullOrWhiteSpace(phone) && PhonePattern.IsMatch(Normalize(phone));
}