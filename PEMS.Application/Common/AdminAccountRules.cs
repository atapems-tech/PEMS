using System.Security.Cryptography;

namespace PEMS.Application.Common;

/// <summary>Rules for resetting an administrator by another one: how long a temporary password lives and how a random one is made.</summary>
public static class AdminAccountRules
{
    public const int TemporaryPasswordLifetimeHours = 24;

    public const int TemporaryPasswordLength = 16;

    // letters that look alike (I, l, O, 0, 1) are left out, so a printed password is not misread
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnpqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Symbols = "@#$%&*?!";

    public static bool IsTemporaryPasswordExpired(bool mustChangePassword, DateTime? expiresAtUtc, DateTime nowUtc)
        => mustChangePassword && expiresAtUtc.HasValue && expiresAtUtc.Value <= nowUtc;

    public static DateTime ExpiryFrom(DateTime nowUtc) => nowUtc.AddHours(TemporaryPasswordLifetimeHours);

    public static string GenerateTemporaryPassword()
    {
        var chars = new List<char>(TemporaryPasswordLength);
        foreach (var set in new[] { Upper, Lower, Digits, Symbols })
        {
            chars.Add(Pick(set));
            chars.Add(Pick(set));
        }

        var all = Upper + Lower + Digits + Symbols;
        while (chars.Count < TemporaryPasswordLength) chars.Add(Pick(all));

        // Fisher-Yates, so nobody can guess where the letters of each group stand
        for (var i = chars.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }

    private static char Pick(string set) => set[RandomNumberGenerator.GetInt32(set.Length)];
}
