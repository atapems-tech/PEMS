using FluentFTP;
using FluentFTP.Exceptions;
using PEMS.Application.Exceptions;
using static PEMS.Application.Definitions.EngineWords;

namespace PEMS.Infrastructure.FileStorage;

/// <summary>The one way to an FTP server (FluentFTP): the upload of the platform. No <paramref name="usePassiveMode"/> leaves the
/// data connection to the library.</summary>
public sealed class FtpStorageProviderClient(string host, int port, string username, string password, string rootPath, bool useSsl, bool? usePassiveMode)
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
            throw new StorageException(StorageErrorCodes.StoragePathInvalid, Say("storage.requestedFilePathInvalid"));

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
                throw new StorageException(StorageErrorCodes.StorageWriteFailed, Say("storage.uploadingFileFtpFailed"));
            return remotePath;
        }
        catch (FtpAuthenticationException ex)
        {
            throw new StorageException(StorageErrorCodes.StorageAuthenticationFailed, Say("storage.ftpAuthenticationFailed"), ex);
        }
        catch (StorageException) { throw; }
        catch (Exception ex)
        {
            throw new StorageException(StorageErrorCodes.StorageUnavailable, Say("storage.connectingFtpServerFailed"), ex);
        }
        finally
        {
            if (client.IsConnected) await client.Disconnect(cancellationToken);
        }
    }
}
