using Microsoft.Extensions.Configuration;
using PEMS.Application.Interfaces;
using PEMS.Infrastructure.FileStorage;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>Sends a file to the FTP server of the settings (<c>Ftp</c>: Host, Port, Username, Password, BaseRemotePath, UseFtps).</summary>
public sealed class FtpUploadService(IConfiguration configuration) : IFtpUploadService
{
    public Task<string> UploadAsync(Stream content, string fileName, string remoteFolder)
    {
        var ftp = configuration.GetSection("Ftp");
        if (string.IsNullOrWhiteSpace(ftp["Host"]) || string.IsNullOrWhiteSpace(ftp["Username"]))
            throw new InvalidOperationException(
                T("نشانی و نام کاربری سرور FTP تنظیم نشده است؛ ابتدا آن‌ها را در تنظیمات (Ftp:Host و Ftp:Username) پر کنید.",
                    "The address and user name of the FTP server are not set; fill in the settings Ftp:Host and Ftp:Username first."));

        var client = new FtpStorageProviderClient(ftp["Host"]!, ftp.GetValue<int?>("Port") ?? 21, ftp["Username"]!, ftp["Password"] ?? "",
            ftp["BaseRemotePath"] ?? "/", ftp.GetValue<bool?>("UseFtps") ?? false, usePassiveMode: null);
        return client.SaveAsync($"{remoteFolder.Trim('/')}/{fileName}", content);
    }
}
