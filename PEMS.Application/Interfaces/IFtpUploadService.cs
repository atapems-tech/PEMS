namespace PEMS.Application.Interfaces;

public interface IFtpUploadService
{
    Task<string> UploadAsync(Stream fileStream, string fileName, string remoteFolder);

    bool IsConfigured { get; }
}
