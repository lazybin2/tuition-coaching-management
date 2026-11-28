using System.Security.Cryptography;

namespace TuitionCoaching.Application.Common;

public static class ReceiptNumber
{
    // 32 characters, no look-alikes (0/O, 1/I)
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    // Example: RCP-2611-K7M2Q9XA4B. The random part is not guessable, so public verification is safe.
    public static string Generate()
    {
        var random = string.Create(10, Alphabet, (span, chars) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        });

        return $"RCP-{BdTime.Today:yyMM}-{random}";
    }
}