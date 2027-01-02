using System.Security.Cryptography;

namespace PEMS.Persistence.Recovery;

/// <summary>One file of a backup, encrypted with the key of its backup: AES-256-CBC, then HMAC-SHA256 over what that gave. In the file: the HMAC (32 bytes), the
/// start value (16 bytes), the encrypted content.</summary>
public static class BackupCipher
{
    public const int KeyBytes = 32;
    private const int MacBytes = 32;

    /// <param name="purpose">the name of the file in the backup, so that one file cannot stand in the place of another.</param>
    public static async Task EncryptAsync(string from, string to, byte[] key, string purpose, CancellationToken ct)
    {
        using var aes = Aes.Create();
        using var mac = new HMACSHA256(Keys(key, purpose, aes));
        await using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var target = File.Create(to);
        target.Position = MacBytes;
        await using (var signed = new CryptoStream(target, mac, CryptoStreamMode.Write, leaveOpen: true))
        {
            await signed.WriteAsync(aes.IV, ct);
            await using var closed = new CryptoStream(signed, aes.CreateEncryptor(), CryptoStreamMode.Write, leaveOpen: true);
            await source.CopyToAsync(closed, ct);
        }
        target.Position = 0;
        await target.WriteAsync(mac.Hash!, ct);
    }

    /// <summary>The file is whole, and it was written with this key.</summary>
    public static async Task<bool> IsWholeAsync(string file, byte[] key, string purpose, CancellationToken ct)
    {
        using var aes = Aes.Create();
        var signer = Keys(key, purpose, aes);
        await using var source = File.OpenRead(file);
        var told = new byte[MacBytes];
        if (await source.ReadAtLeastAsync(told, MacBytes, throwOnEndOfStream: false, ct) < MacBytes) return false;
        var now = await HMACSHA256.HashDataAsync(signer, source, ct);
        return CryptographicOperations.FixedTimeEquals(told, now);
    }

    /// <summary>Nothing is written when the file is not whole.</summary>
    public static async Task DecryptAsync(string from, Func<Stream> to, byte[] key, string purpose, CancellationToken ct)
    {
        if (!await IsWholeAsync(from, key, purpose, ct)) throw new InvalidDataException(Say("backup.filesDamaged"));
        using var aes = Aes.Create();
        Keys(key, purpose, aes);
        await using var source = File.OpenRead(from);
        source.Position = MacBytes;
        var start = new byte[aes.BlockSize / 8];
        await source.ReadExactlyAsync(start, ct);
        aes.IV = start;
        await using var open = new CryptoStream(source, aes.CreateDecryptor(), CryptoStreamMode.Read);
        await using var target = to();
        await open.CopyToAsync(target, ct);
    }

    /// <summary>Gives <paramref name="aes"/> its key and returns the one of the HMAC.</summary>
    private static byte[] Keys(byte[] key, string purpose, Aes aes)
    {
        var both = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, KeyBytes * 2, info: System.Text.Encoding.UTF8.GetBytes("PEMS backup " + purpose));
        aes.Key = both[..KeyBytes];
        return both[KeyBytes..];
    }
}
