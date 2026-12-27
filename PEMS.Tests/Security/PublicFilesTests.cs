using Microsoft.Extensions.FileProviders;
using PEMS.Web.Configuration;

namespace PEMS.Tests.Security;

/// <summary>An uploaded file under wwwroot is never a static file; the other files are.</summary>
public sealed class PublicFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pems-public-").FullName;
    private readonly PhysicalFileProvider _disk;
    private readonly PublicFiles _files;

    public PublicFilesTests()
    {
        foreach (var name in new[] { "site.css", "uploads-help.css", "uploads/moc/a.txt" })
        {
            var path = Path.Combine(_root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "test");
        }
        _disk = new PhysicalFileProvider(_root);
        _files = new PublicFiles(_disk, _root);
    }

    public void Dispose()
    {
        _disk.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("/uploads/moc/a.txt")]
    [InlineData("/UPLOADS/moc/a.txt")]
    [InlineData("//uploads/moc/a.txt")]
    [InlineData("///uploads//moc/a.txt")]
    [InlineData("/\\uploads\\moc\\a.txt")]
    [InlineData("/uploads./moc/a.txt")]
    public void An_uploaded_file_is_not_found(string address) => Assert.False(_files.GetFileInfo(address).Exists);

    [Theory]
    [InlineData("/site.css")]
    [InlineData("/uploads-help.css")]
    public void Every_other_file_is_found(string address) => Assert.True(_files.GetFileInfo(address).Exists);
}
