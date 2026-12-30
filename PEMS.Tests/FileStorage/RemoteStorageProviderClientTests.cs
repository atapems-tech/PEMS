using Microsoft.Extensions.Configuration;
using PEMS.Application.Exceptions;
using PEMS.Infrastructure.FileStorage;
using PEMS.Persistence.Services;

namespace PEMS.Tests.FileStorage;

/// <summary>
/// A network error of FTP or SFTP becomes a StorageException; no exception of the library comes out. The tests aim at a host that cannot be resolved, so
/// they need no server and no internet.
/// </summary>
public class RemoteStorageProviderClientTests
{
    private const string UnresolvableHost = "pems-nonexistent-host.invalid";

    [Fact]
    public async Task Ftp_SaveAsync_UnreachableHost_ThrowsStorageExceptionNotRawLibraryException()
    {
        var client = new FtpStorageProviderClient(UnresolvableHost, 21, "user", "pass", "/root", useSsl: false, usePassiveMode: true);

        await using var content = new MemoryStream(new byte[] { 1, 2, 3 });
        await Assert.ThrowsAsync<StorageException>(() => client.SaveAsync("file.txt", content));
    }

    [Fact]
    public async Task The_upload_of_the_platform_goes_the_same_way_and_asks_its_settings_first()
    {
        FtpUploadService Upload(params (string, string?)[] settings)
            => new(new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => s.Item1, s => s.Item2)).Build());

        await using var content = new MemoryStream([1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Upload(("Ftp:Host", UnresolvableHost)).UploadAsync(content, "a.pdf", "x"));
        await Assert.ThrowsAsync<StorageException>(
            () => Upload(("Ftp:Host", UnresolvableHost), ("Ftp:Username", "user")).UploadAsync(content, "a.pdf", "x"));
    }
}
