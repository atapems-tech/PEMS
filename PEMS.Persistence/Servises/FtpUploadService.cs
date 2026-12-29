using Microsoft.Extensions.Configuration;
using PEMS.Application.Interfaces;
using PEMS.Infrastructure.FileStorage;

namespace PEMS.Persistence.Services;

/// <summary>Sends a file to the FTP server of the settings (<c>Ftp</c>: Host, Port, Username, Password, BaseRemotePath, UseFtps).</summary>
public sealed class FtpUploadService(IConfiguration configuration) : IFtpUploadService
{
    public Task<string> UploadAsync(Stream content, string fileName, string remoteFolder)
    {
        var ftp = configuration.GetSection("Ftp");
        if (string.IsNullOrWhiteSpace(ftp["Host"]) || string.IsNullOrWhiteSpace(ftp["Username"]))
            throw new InvalidOperationException(
                Say("storage.ftpNotSet"));

        var client = new FtpStorageProviderClient(ftp["Host"]!, ftp.GetValue<int?>("Port") ?? 21, ftp["Username"]!, ftp["Password"] ?? "",
            ftp["BaseRemotePath"] ?? "/", ftp.GetValue<bool?>("UseFtps") ?? false, usePassiveMode: null);
        return client.SaveAsync($"{remoteFolder.Trim('/')}/{fileName}", content);
    }
}
