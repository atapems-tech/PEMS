using System.IO.Compression;
using System.Text;
using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

/// <summary>Signs the list of a release folder or of a package. Everything the list names is checked first: nothing is signed that is not complete.</summary>
public static class ListSigner
{
    /// <summary>The envelope over the content of a list.</summary>
    public static string Sign(byte[] content, VendorSigner signer)
        => SignedFileCodec.Create(FileFormats.List, content, FileFormats.AlgVendor, signer.KeyId, signer.Sign);

    /// <summary>Puts the signed list into a folder in the place of the unsigned one.</summary>
    public static ProductList SignFolder(string folder, VendorSigner signer)
    {
        var unsigned = Path.Combine(folder, ProductListFile.Unsigned);
        if (!File.Exists(unsigned)) throw new InvalidOperationException($"{folder} has no {ProductListFile.Unsigned}.");
        var content = File.ReadAllBytes(unsigned);
        var list = Checked(content);
        if (ProductFolder.Check(folder, list) is { Count: > 0 } wrong)
            throw new InvalidOperationException("Not signed: " + string.Join(", ", wrong.Take(10).Select(w => $"{w.Path} ({w.Problem})")));
        File.WriteAllText(Path.Combine(folder, ProductListFile.Signed), Sign(content, signer));
        File.Delete(unsigned);
        return list;
    }

    /// <summary>The same package with its list signed.</summary>
    public static byte[] SignPackage(byte[] package, VendorSigner signer)
    {
        using var buffer = new MemoryStream();
        buffer.Write(package);
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var unsigned = zip.GetEntry(ProductListFile.Unsigned) ?? throw new InvalidOperationException($"The package has no {ProductListFile.Unsigned}.");
            var content = BytesOf(unsigned);
            var list = Checked(content);
            foreach (var file in list.Files)
                if (zip.GetEntry(ProductListFile.FilesFolder + file.Path) is not { } entry || ProductListFile.Hash(BytesOf(entry)) != file.Sha256)
                    throw new InvalidOperationException($"Not signed: {file.Path} is missing or changed.");
            if (zip.Entries.Count != list.Files.Count + 1) throw new InvalidOperationException("Not signed: the package holds a file its list does not name.");
            unsigned.Delete();
            using var signed = zip.CreateEntry(ProductListFile.Signed).Open();
            signed.Write(Encoding.UTF8.GetBytes(Sign(content, signer)));
        }
        return buffer.ToArray();
    }

    private static ProductList Checked(byte[] content)
    {
        var read = ProductListFile.ReadUnsigned(content);
        return read.Ok ? read.Value!.List : throw new InvalidOperationException($"The list is not right: {read.Failure} {read.Detail}");
    }

    internal static byte[] BytesOf(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
