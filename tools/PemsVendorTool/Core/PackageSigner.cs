using System.Globalization;
using System.IO.Compression;
using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

/// <summary>Signs a package of single modules or rows for a client. It is made in PEMS (Migrator center) of an installation that has the module, and the client
/// runs it on the same page; no program file is in it, so nothing is started again.</summary>
public sealed class PackageSigner(VersionLedger versions, ClientLedger clients, TimeProvider time)
{
    /// <summary>Checks that the modules fit the core of the site, writes the signed file into <paramref name="folder"/> and enters the delivery; returns its
    /// path. The delivery has the checksum of the signed list: the client's page shows the same one, and a report names it.</summary>
    public string Sign(Deployment site, byte[] package, VendorSigner signer, string folder, string operatorName)
    {
        var signed = ListSigner.SignPackage(package, signer);
        versions.Know(signer.KeyId, signer.PublicKey, operatorName, time.GetUtcNow());
        using var zip = new ZipArchive(new MemoryStream(signed), ZipArchiveMode.Read);
        using var text = new StreamReader(zip.GetEntry(ProductListFile.Signed)!.Open());
        var read = ProductListFile.ReadSigned(text.ReadToEnd(), versions.Keys());
        if (!read.Ok) throw new InvalidOperationException($"The package is not right: {read.Failure} {read.Detail}");
        var (list, hash) = (read.Value!.List, read.Value.Hash);
        if (list.Kind is not (PackageKind.Definitions or PackageKind.Feed))
            throw new InvalidOperationException("This is no package of modules or rows: a whole version goes by the page Updates.");
        if (VersionOrder.Misfit(list.Parts, site.Version) is { } part)
            throw new InvalidOperationException($"{part.Name} {part.Version} works with {part.Fits!.From} to {part.Fits.To ?? "any newer one"}; {site.Site} has {site.Version}.");

        UpdateBuilder.Refuse(list.DataSets.Select(d => d.Entity).Where(e => !ShippedContent.Own.IsBasic(e)).Concat(ShippedContent.ForeignIn(
            zip.Entries.Where(e => e.FullName.StartsWith(ProductListFile.FilesFolder + "definitions/", StringComparison.Ordinal)).Select(ListSigner.BytesOf), program: null)));

        var modules = list.Parts.Where(p => p.Kind == ListPart.Module).Select(p => $"{p.Name}-{p.Version}").ToList();
        var name = modules.Count is > 0 and < 4 ? string.Join("-", modules) : list.Kind.ToString().ToLowerInvariant();
        var now = time.GetLocalNow();
        var file = Path.Combine(Directory.CreateDirectory(folder).FullName, $"pems-{name}-{now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.zip");
        File.WriteAllBytes(file, signed);
        clients.DeliverMade(site.CustomerRef, list.Product, Path.GetFileName(file), hash, DateOnly.FromDateTime(now.DateTime), "made here to download", operatorName);
        return file;
    }
}
