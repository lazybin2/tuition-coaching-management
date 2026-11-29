namespace TuitionCoaching.Application.Notifications;

public static class WhatsAppLink
{
    // 01712345678 becomes 8801712345678. Numbers that start with "+" keep their own country code.
    public static string ToInternational(string phone)
    {
        var trimmed = phone.Trim();
        var digits = new string(trimmed.Where(char.IsDigit).ToArray());

        if (trimmed.StartsWith('+')) return digits;
        if (digits.StartsWith("880")) return digits;
        if (digits.StartsWith('0')) return "88" + digits;
        return digits;
    }

    public static string Build(string phone, string message)
        => $"https://wa.me/{ToInternational(phone)}?text={Uri.EscapeDataString(message)}";
}