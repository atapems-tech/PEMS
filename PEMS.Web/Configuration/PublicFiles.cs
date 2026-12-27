using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace PEMS.Web.Configuration;

/// <summary>
/// The files under wwwroot that everybody may read: all but the uploaded ones. The place of the file on the disk decides.
/// </summary>
public sealed class PublicFiles(IFileProvider files, string webRoot) : IFileProvider
{
    private readonly string _uploads = Path.Combine(Path.GetFullPath(webRoot), "uploads");

    public IFileInfo GetFileInfo(string subpath)
    {
        var file = files.GetFileInfo(subpath);
        return IsUploaded(file) ? new NotFoundFileInfo(file.Name) : file;
    }

    public IDirectoryContents GetDirectoryContents(string subpath) => files.GetDirectoryContents(subpath);

    public IChangeToken Watch(string filter) => files.Watch(filter);

    private bool IsUploaded(IFileInfo file) =>
        file.PhysicalPath is { } path && Path.GetFullPath(path).StartsWith(_uploads + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
