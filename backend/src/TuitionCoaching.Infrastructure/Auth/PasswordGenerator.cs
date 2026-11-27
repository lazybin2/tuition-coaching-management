using System.Security.Cryptography;

namespace TuitionCoaching.Infrastructure.Auth;

public static class PasswordGenerator
{
    // No look-alike characters (0/O, 1/l/I) so it is easy to read out loud or on paper
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";

    public static string Generate(int length = 10)
    {
        return string.Create(length, Alphabet, (span, chars) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        });
    }
}