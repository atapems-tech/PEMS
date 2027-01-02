using System.Security.Cryptography;
using PEMS.Persistence.Recovery;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-1588: what an encrypted backup opens with, and that a changed file is not opened at all.</summary>
public sealed class BackupCipherTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pems-cipher-").FullName;
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(BackupCipher.KeyBytes);
    private string At(string name) => Path.Combine(_root, name);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<byte[]> ClosedAsync(int size)
    {
        var content = RandomNumberGenerator.GetBytes(size);
        await File.WriteAllBytesAsync(At("open"), content);
        await BackupCipher.EncryptAsync(At("open"), At("closed"), _key, "database.bak", default);
        return content;
    }

    [Theory, InlineData(0), InlineData(15), InlineData(16), InlineData(300_001)]
    public async Task What_was_closed_opens_as_it_was(int size)
    {
        var content = await ClosedAsync(size);
        await BackupCipher.DecryptAsync(At("closed"), () => File.Create(At("again")), _key, "database.bak", default);
        Assert.Equal(content, await File.ReadAllBytesAsync(At("again")));
    }

    [Theory, InlineData(0), InlineData(40), InlineData(-1)]
    public async Task One_changed_byte_keeps_the_file_closed(int place)
    {
        await ClosedAsync(5_000);
        var bytes = await File.ReadAllBytesAsync(At("closed"));
        bytes[place < 0 ? bytes.Length - 1 : place] ^= 1;
        await File.WriteAllBytesAsync(At("closed"), bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => BackupCipher.DecryptAsync(At("closed"), () => File.Create(At("again")), _key, "database.bak", default));
        Assert.False(File.Exists(At("again")));
    }

    [Fact]
    public async Task Another_key_another_place_and_a_cut_file_do_not_open()
    {
        await ClosedAsync(5_000);
        Assert.False(await BackupCipher.IsWholeAsync(At("closed"), RandomNumberGenerator.GetBytes(BackupCipher.KeyBytes), "database.bak", default));
        Assert.False(await BackupCipher.IsWholeAsync(At("closed"), _key, "data.zip", default));
        await File.WriteAllBytesAsync(At("closed"), new byte[10]);
        Assert.False(await BackupCipher.IsWholeAsync(At("closed"), _key, "database.bak", default));
    }

    [Fact]
    public void A_later_password_does_not_open_an_older_backup()
    {
        var (key, kept) = BackupPassword.Of("the first password").NewKey(null);
        Assert.Equal(key, kept.KeyBy("the first password"));
        Assert.Null(kept.KeyBy("the second password"));
        Assert.Null(kept.KeyHere(null));
    }
}
