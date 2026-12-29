using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace PEMS.Infrastructure.FileStorage;

/// <summary>A provider reached by SFTP (SSH.NET), signed in with a user name and a password.</summary>
public sealed class SftpStorageProviderClient(string host, int port, string username, string password, string rootPath) : IStorageProviderClient
{
    private readonly string _rootPath = string.IsNullOrWhiteSpace(rootPath) ? "/" : rootPath;

    private SftpClient CreateClient() => new(host, port <= 0 ? 22 : port, username, password)
    {
        ConnectionInfo = { Timeout = TimeSpan.FromSeconds(10) }
    };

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

    public async Task<StorageHealthResultDto> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        using var client = CreateClient();
        var probe = $"{_rootPath.TrimEnd('/')}/{StorageConnectionTest.ProbePath()}";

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
