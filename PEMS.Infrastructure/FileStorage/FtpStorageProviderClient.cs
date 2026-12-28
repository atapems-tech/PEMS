using FluentFTP;
using FluentFTP.Exceptions;
using PEMS.Application.DTOs;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Infrastructure.FileStorage;

/// <summary>The one way to an FTP server (FluentFTP): the test of a provider and the upload of the platform. No <paramref name="usePassiveMode"/> leaves the
/// data connection to the library.</summary>
public sealed class FtpStorageProviderClient(string host, int port, string username, string password, string rootPath, bool useSsl, bool? usePassiveMode)
    : IStorageProviderClient
{
    private readonly string _rootPath = string.IsNullOrWhiteSpace(rootPath) ? "/" : rootPath;

    private AsyncFtpClient CreateClient()
    {
        var client = new AsyncFtpClient(host, username, password, port);
        if (useSsl) client.Config.EncryptionMode = FtpEncryptionMode.Explicit;
        if (usePassiveMode is { } passive) client.Config.DataConnectionType = passive ? FtpDataConnectionType.PASV : FtpDataConnectionType.PORT;
        client.Config.ConnectTimeout = 10000;
        client.Config.ReadTimeout = 30000;
        return client;
    }

    private string ResolveRemotePath(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (normalized.Contains(".."))
            throw new StorageException(StorageErrorCodes.StoragePathInvalid, T("مسیر فایل درخواستی نامعتبر است.", "The requested file path is invalid."));

        return $"{_rootPath.TrimEnd('/')}/{normalized}";
    }

    /// <summary>Writes the file below the root folder and gives its full path; an older file of that name is replaced.</summary>
    public async Task<string> SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken = default)
    {
        await using var client = CreateClient();
        try
        {
            await client.Connect(cancellationToken);
            var remotePath = ResolveRemotePath(relativePath);
            var status = await client.UploadStream(content, remotePath, FtpRemoteExists.Overwrite, createRemoteDir: true, token: cancellationToken);
            if (status != FtpStatus.Success)
                throw new StorageException(StorageErrorCodes.StorageWriteFailed, T("آپلود فایل روی FTP ناموفق بود.", "Uploading the file to FTP failed."));
            return remotePath;
        }
        catch (FtpAuthenticationException ex)
        {
            throw new StorageException(StorageErrorCodes.StorageAuthenticationFailed, T("احراز هویت FTP ناموفق بود.", "FTP authentication failed."), ex);
        }
        catch (StorageException) { throw; }
        catch (Exception ex)
        {
            throw new StorageException(StorageErrorCodes.StorageUnavailable, T("اتصال به سرور FTP ناموفق بود.", "Connecting to the FTP server failed."), ex);
        }
        finally
        {
            if (client.IsConnected) await client.Disconnect(cancellationToken);
        }
    }

    public async Task<StorageHealthResultDto> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        await using var client = CreateClient();
        var probe = ResolveRemotePath(StorageConnectionTest.ProbePath());

        return await new StorageConnectionTest
        {
            Protocol = "FTP",
            RootPath = _rootPath,
            Connect = () => client.Connect(cancellationToken),
            IsSignInRefusal = ex => ex is FtpAuthenticationException,
            RootExists = () => client.DirectoryExists(_rootPath, cancellationToken),
            Write = async () =>
            {
                await using var content = StorageConnectionTest.ProbeContent();
                return await client.UploadStream(content, probe, FtpRemoteExists.Overwrite, createRemoteDir: true, token: cancellationToken)
                    == FtpStatus.Success;
            },
            Read = async () =>
            {
                await using var read = new MemoryStream();
                return await client.DownloadStream(read, probe, token: cancellationToken);
            },
            Delete = async () =>
            {
                if (await client.FileExists(probe, cancellationToken)) await client.DeleteFile(probe, cancellationToken);
                return true;
            },
            Disconnect = () => client.Disconnect(cancellationToken)
        }.RunAsync();
    }
}
