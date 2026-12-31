using System.Security.Cryptography;
using System.Text;

namespace PEMS.Application.Common;

/// <summary>Rules of the one-time recovery codes of an administrator: making, normalizing, hashing and checking them.</summary>
public static class RecoveryCodeRules
{
    public const int CodesPerSet = 10;
    public const int CodeLength = 16;
    public const int GroupLength = 4;
    public const int SaltLength = 16;
    public const int HashLength = 32;

    // A code has 80 bits, so many iterations are not needed: this only slows an offline attack on a database backup, and checking 10 codes in one try stays
    // fast.
    public const int Pbkdf2Iterations = 10_000;

    // without letters that look alike (I, O, 0, 1): exactly 32 characters
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static IReadOnlyList<string> GenerateSet()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        while (set.Count < CodesPerSet) set.Add(GenerateCode());
        return set.ToList();
    }

    public static string GenerateCode()
    {
        var sb = new StringBuilder(CodeLength + CodeLength / GroupLength);
        for (var i = 0; i < CodeLength; i++)
        {
            if (i > 0 && i % GroupLength == 0) sb.Append('-');
            sb.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
        }
        return sb.ToString();
    }

    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var sb = new StringBuilder(CodeLength);
        foreach (var ch in code)
        {
            if (ch is '-' or ' ' or '\t') continue;
            var c = char.ToUpperInvariant(ch);
            if (Alphabet.IndexOf(c) < 0) return null;
            sb.Append(c);
        }
        return sb.Length == CodeLength ? sb.ToString() : null;
    }

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(SaltLength);

    public static byte[] Hash(string normalizedCode, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(normalizedCode), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, HashLength);

    public static bool Matches(string normalizedCode, byte[] salt, byte[] expectedHash) =>
        CryptographicOperations.FixedTimeEquals(Hash(normalizedCode, salt), expectedHash);
}
