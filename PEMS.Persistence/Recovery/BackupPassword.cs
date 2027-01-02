using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace PEMS.Persistence.Recovery;

/// <summary>What stays here of the password of the backups: a pair of keys (RSA). The open one encrypts every new backup, so the daily one needs no person; the
/// other one is closed with the password (PKCS #8), and nobody opens it without.</summary>
public sealed record BackupPassword(string OpenKey, string ClosedKey)
{
    public const int Shortest = 12;
    private const int Bits = 3072, Rounds = 600_000;

    public static BackupPassword Of(string password)
    {
        using var pair = RSA.Create(Bits);
        return new(Convert.ToBase64String(pair.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(pair.ExportEncryptedPkcs8PrivateKey(password,
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, Rounds))));
    }

    /// <summary>The key of one new backup and how it is kept.</summary>
    /// <param name="here">given for a backup this server has to bring back without a person.</param>
    public (byte[] Key, BackupLock Lock) NewKey(IDataProtector? here)
    {
        using var open = RSA.Create();
        open.ImportSubjectPublicKeyInfo(Convert.FromBase64String(OpenKey), out _);
        var key = RandomNumberGenerator.GetBytes(BackupCipher.KeyBytes);
        return (key, new(ClosedKey, Convert.ToBase64String(open.Encrypt(key, RSAEncryptionPadding.OaepSHA256)),
            here is null ? null : Convert.ToBase64String(here.Protect(key))));
    }
}

/// <summary>How the key of an encrypted backup is found again; stands in its description.</summary>
/// <param name="ClosedKey">the key pair of the password this backup was made with, closed with it: a later password does not open it.</param>
/// <param name="Key">the key of the backup, for that pair.</param>
/// <param name="Here">the same key, for this server alone; only for the backup before an update or a restore.</param>
public sealed record BackupLock(string ClosedKey, string Key, string? Here)
{
    /// <summary>Null when the password is not the one.</summary>
    public byte[]? KeyBy(string password)
    {
        using var pair = RSA.Create();
        try
        {
            pair.ImportEncryptedPkcs8PrivateKey(password, Convert.FromBase64String(ClosedKey), out _);
            return pair.Decrypt(Convert.FromBase64String(Key), RSAEncryptionPadding.OaepSHA256);
        }
        catch (CryptographicException) { return null; }   // the answer: a wrong password
    }

    /// <summary>Null when this backup was not made to come back by itself, or comes from another server.</summary>
    public byte[]? KeyHere(IDataProtector? here)
    {
        if (Here is null || here is null) return null;
        try { return here.Unprotect(Convert.FromBase64String(Here)); }
        catch (CryptographicException) { return null; }
    }
}
