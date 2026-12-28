namespace PEMS.Application.Interfaces;

public interface IFtpUploadService
{
    /// <summary>Sends the file and gives its full path on the server.</summary>
    Task<string> UploadAsync(Stream content, string fileName, string remoteFolder);
}
