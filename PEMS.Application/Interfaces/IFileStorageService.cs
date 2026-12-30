namespace PEMS.Application.Interfaces;

/// <summary>The returned key is a relative text, neither a physical path nor a public address: only this service turns it into bytes.</summary>
public interface IFileStorageService
{
    /// <summary>Saves the content. logicalFolder only sorts the files (such as vdr/comments or letters); the file name is always a GUID this service makes,
    /// never the user's input, so no path can be smuggled in.</summary>
    Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content);

    Task<Stream> OpenReadAsync(string key);

    Task<bool> ExistsAsync(string key);

    Task DeleteAsync(string key);
}
