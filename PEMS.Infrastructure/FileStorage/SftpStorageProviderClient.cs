using PEMS.Application.DTOs;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using Renci.SshNet;
using Renci.SshNet.Common;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Infrastructure.FileStorage;

/// <summary>
/// طبق «PEMS — Enterprise File Storage Management» بند ۹: پیاده‌سازی SFTP با SSH.NET (تنها
/// کتابخانه‌ی بالغ/نگهداری‌شده‌ی SFTP برای NET - پیش از این هیچ کد SFTP در پروژه وجود نداشت،
/// طبق ممیزی مستقیم این نشست). معماری برای PrivateKey/Passphrase آینده آماده است (بند ۹) -
/// فعلاً فقط Username/Password پیاده‌سازی شده، بدون نیاز به تغییر مدل Domain برای افزودن آن بعداً.
/// </summary>
public class SftpStorageProviderClient : IStorageProviderClient
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _username;
    private readonly string _password;
    private readonly string _rootPath;

    public SftpStorageProviderClient(string host, int port, string username, string password, string rootPath)
    {
        _host = host;
        _port = port <= 0 ? 22 : port;
        _username = username;
        _password = password;
        _rootPath = string.IsNullOrWhiteSpace(rootPath) ? "/" : rootPath;
    }

    private SftpClient CreateClient() => new(_host, _port, _username, _password)
    {
        ConnectionInfo = { Timeout = TimeSpan.FromSeconds(10) }
    };

    private string ResolveRemotePath(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (normalized.Contains(".."))
            throw new StorageException(StorageErrorCodes.StoragePathInvalid, T("مسیر فایل درخواستی نامعتبر است.", "The requested file path is invalid."));

        return $"{_rootPath.TrimEnd('/')}/{normalized}";
    }

    private static void EnsureRemoteDirectory(SftpClient client, string remotePath)
    {
        var dir = remotePath[..remotePath.LastIndexOf('/')];
        if (string.IsNullOrEmpty(dir)) return;

        var parts = dir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = "";
        foreach (var part in parts)
        {
            current += "/" + part;
            if (!client.Exists(current)) client.CreateDirectory(current);
        }
    }

    public async Task SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken = default)
    {
        using var client = CreateClient();
        try
        {
            await client.ConnectAsync(cancellationToken);
            var remotePath = ResolveRemotePath(relativePath);
            EnsureRemoteDirectory(client, remotePath);
            await client.UploadFileAsync(content, remotePath, cancellationToken);
        }
        catch (SshAuthenticationException ex)
        {
            throw new StorageException(StorageErrorCodes.StorageAuthenticationFailed, T("احراز هویت SFTP ناموفق بود.", "SFTP authentication failed."), ex);
        }
        catch (StorageException) { throw; }
        catch (Exception ex)
        {
            throw new StorageException(StorageErrorCodes.StorageWriteFailed, T("آپلود فایل روی SFTP ناموفق بود.", "Uploading the file to SFTP failed."), ex);
        }
        finally
        {
            if (client.IsConnected) client.Disconnect();
        }
    }

    public async Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        // طبق بند ۲۷: کل فایل در حافظه بافر نمی‌شود - به یک فایل موقت دانلود می‌شود
        using var client = CreateClient();
        var tempPath = Path.Combine(Path.GetTempPath(), $"pems_sftp_{Guid.NewGuid()}.tmp");

        try
        {
            await client.ConnectAsync(cancellationToken);
            var remotePath = ResolveRemotePath(relativePath);

            if (!client.Exists(remotePath))
                throw new StorageException(StorageErrorCodes.StorageReadFailed,
                    T("فایل درخواستی روی SFTP یافت نشد.", "The requested file was not found on SFTP."));

            await using (var tempStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
                await client.DownloadFileAsync(remotePath, tempStream, cancellationToken);

            return new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.DeleteOnClose);
        }
        catch (SshAuthenticationException ex)
        {
            throw new StorageException(StorageErrorCodes.StorageAuthenticationFailed, T("احراز هویت SFTP ناموفق بود.", "SFTP authentication failed."), ex);
        }
        catch (StorageException) { throw; }
        catch (Exception ex)
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
            throw new StorageException(StorageErrorCodes.StorageUnavailable, T("اتصال به سرور SFTP ناموفق بود.", "Connecting to the SFTP server failed."), ex);
        }
        finally
        {
            if (client.IsConnected) client.Disconnect();
        }
    }

    public async Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        using var client = CreateClient();
        try
        {
            await client.ConnectAsync(cancellationToken);
            return client.Exists(ResolveRemotePath(relativePath));
        }
        catch (Exception ex)
        {
            throw new StorageException(StorageErrorCodes.StorageUnavailable, T("اتصال به سرور SFTP ناموفق بود.", "Connecting to the SFTP server failed."), ex);
        }
        finally
        {
            if (client.IsConnected) client.Disconnect();
        }
    }

    public async Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        using var client = CreateClient();
        try
        {
            await client.ConnectAsync(cancellationToken);
            var remotePath = ResolveRemotePath(relativePath);
            if (client.Exists(remotePath)) await client.DeleteFileAsync(remotePath, cancellationToken);
        }
        catch (Exception ex)
        {
            throw new StorageException(StorageErrorCodes.StorageDeleteFailed, T("حذف فایل از SFTP ناموفق بود.", "Deleting the file from SFTP failed."), ex);
        }
        finally
        {
            if (client.IsConnected) client.Disconnect();
        }
    }

    public async Task<StorageHealthResultDto> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        using var client = CreateClient();
        var probe = ResolveRemotePath(StorageConnectionTest.ProbePath());

        return await new StorageConnectionTest
        {
            Protocol = "SFTP",
            RootPath = _rootPath,
            Connect = () => client.ConnectAsync(cancellationToken),
            IsSignInRefusal = ex => ex is SshAuthenticationException,
            RootExists = () => Task.FromResult(client.Exists(_rootPath)),
            Write = async () =>
            {
                EnsureRemoteDirectory(client, probe);
                await using var content = StorageConnectionTest.ProbeContent();
                await client.UploadFileAsync(content, probe, cancellationToken);
                return true;
            },
            Read = async () =>
            {
                await using var read = new MemoryStream();
                await client.DownloadFileAsync(probe, read, cancellationToken);
                return true;
            },
            Delete = async () =>
            {
                if (client.Exists(probe)) await client.DeleteFileAsync(probe, cancellationToken);
                return true;
            },
            Disconnect = () =>
            {
                client.Disconnect();
                return Task.CompletedTask;
            }
        }.RunAsync();
    }
}
