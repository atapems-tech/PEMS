using System.IO.Compression;
using System.Text;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Migration;

// One zip carries an install, an update, a feed or definitions: its signed list (pems-list.json, plan/adr/0018) and below files/ what the list names.

/// <summary>What the migrator will do after detection (<see cref="Import"/>: the definitions of a definitions package become drafts in the open change
/// set).</summary>
public enum PackageAction { Install, Update, Feed, Refeed, Refused, Import }

/// <summary>A package that was read and verified: its list, whether a trusted key signed it, the hash of the list and its files by their path.</summary>
public sealed record PackageContent(ProductList List, bool IsSigned, string Hash, IReadOnlyDictionary<string, byte[]> Files);

/// <summary>The state of the database the detector compares the package with.</summary>
public sealed record DatabaseState(bool IsEmpty, string? ProductVersion, IReadOnlySet<string> AppliedPackageHashes);

/// <summary>The answer: the action and why, for a refusal the reason in plain words.</summary>
public sealed record PackagePlan(PackageAction Action, TranslatableText Reason);

/// <summary>A package that is not accepted; the reason in every language, the message of the exception in English.</summary>
public sealed class PackageRefusedException(TranslatableText reason) : Exception(DefaultTexts.In(reason, "en"))
{
    public TranslatableText Reason { get; } = reason;
}

public static class MigrationPackage
{
    /// <summary>The folder of the definition files of every kind of package: one exported item (kind, key, app, title, description, payload, content hash,
    /// version) per file.</summary>
    public const string DefinitionsFolder = "definitions/";
    private const long MaxEntryBytes = 200L * 1024 * 1024;

    /// <summary>The zip of a list and its files. The list is not signed here: the program has no signing key, the vendor tool signs the package.</summary>
    public static byte[] Build(ProductList list, IReadOnlyDictionary<string, byte[]> files)
    {
        var content = ProductListFile.ToBytes(list with
        {
            BuildDate = list.BuildDate ?? DateOnly.FromDateTime(Clock.UtcNow),
            Files = files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => new ListFile(f.Key, f.Value.Length, ProductListFile.Hash(f.Value))).ToList(),
        });
        CheckContent(Accepted(ProductListFile.ReadUnsigned(content), hasKeys: true).List);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] bytes) { using var s = zip.CreateEntry(name).Open(); s.Write(bytes); }
            Add(ProductListFile.Unsigned, content);
            foreach (var f in files) Add(ProductListFile.FilesFolder + f.Key, f.Value);
        }
        return output.ToArray();
    }

    /// <summary>Reads and verifies a package: the zip shape, the list, its signature, the checksum of every file, and no file the list does not name. Only a
    /// package of definitions may be unsigned. Throws <see cref="PackageRefusedException"/> for anything wrong.</summary>
    public static PackageContent Read(byte[] package, TrustedKeySet trust)
    {
        var entries = Unzip(package);
        var signed = entries.Remove(ProductListFile.Signed, out var envelope);
        if (entries.Remove(ProductListFile.Unsigned, out var content) == signed)   // none, or both
            throw new PackageRefusedException(DefaultTexts.Text("packageProblem.noList"));
        var read = Accepted(signed ? ProductListFile.ReadSigned(Encoding.UTF8.GetString(envelope!), trust) : ProductListFile.ReadUnsigned(content!),
            trust.Keys.Count > 0);
        var list = read.List;
        if (!signed && list.Kind != PackageKind.Definitions) throw new PackageRefusedException(DefaultTexts.Text("packageProblem.notSigned"));

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in list.Files)
        {
            if (!entries.Remove(ProductListFile.FilesFolder + file.Path, out var bytes))
                throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileMissing", file.Path));
            if (ProductListFile.Hash(bytes) != file.Sha256) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileChanged", file.Path));
            files[file.Path] = bytes;
        }
        if (entries.Keys.FirstOrDefault() is { } extra) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileNotListed", extra));
        CheckContent(list);
        if (signed && ShippedContent.ForeignIn(DefinitionsOf(files), OfProgram).FirstOrDefault() is { } foreign)
            throw new PackageRefusedException(DefaultTexts.Format("packageProblem.userData", foreign));
        return new(list, signed, read.Hash, files);
    }

    private static IEnumerable<byte[]> DefinitionsOf(IReadOnlyDictionary<string, byte[]> files)
        => files.Where(f => f.Key.StartsWith(DefinitionsFolder, StringComparison.Ordinal)).Select(f => f.Value);

    private static byte[]? OfProgram(string file) => Path.Combine(AppContext.BaseDirectory, file) is var at && File.Exists(at) ? File.ReadAllBytes(at) : null;

    // every file of the zip by its name
    private static Dictionary<string, byte[]> Unzip(byte[] package)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/')) continue;
                if (!ProductListFile.IsSafePath(e.FullName)) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileName", e.FullName));
                if (e.Length > MaxEntryBytes) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileTooLarge", e.FullName));
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                entries[e.FullName] = ms.ToArray();
            }
        }
        catch (InvalidDataException) { throw new PackageRefusedException(DefaultTexts.Text("packageProblem.notZip")); }
        return entries;
    }

    /// <summary>The list that was read; a list that is not accepted is refused in plain words.</summary>
    private static ReadList Accepted(LicenseResult<ReadList> read, bool hasKeys) => read.Ok ? read.Value! : throw new PackageRefusedException(read.Failure switch
    {
        LicenseFailure.UnknownKey when !hasKeys => DefaultTexts.Text("packageProblem.noKey"),
        LicenseFailure.UnknownKey or LicenseFailure.KeyRetired => DefaultTexts.Format("packageProblem.signerUnknown", read.Detail),
        LicenseFailure.BadSignature or LicenseFailure.UnknownAlgorithm => DefaultTexts.Text("packageProblem.signature"),
        LicenseFailure.UnknownVersion => DefaultTexts.Format("packageProblem.format", read.Detail, ProductListFile.CurrentForm),
        LicenseFailure.TooLarge => DefaultTexts.Format("packageProblem.fileTooLarge", ProductListFile.Signed),
        _ => DefaultTexts.Format("packageProblem.list", read.Detail),
    });

    /// <summary>What the kind of a package may carry, and that every data set has its file.</summary>
    private static void CheckContent(ProductList list)
    {
        foreach (var set in list.DataSets)
        {
            if (set.Mode is not ("append" or "overwrite" or "merge"))
                throw new PackageRefusedException(DefaultTexts.Format("packageProblem.dataSetMode", set.Mode));
            if (!ShippedContent.Own.IsBasic(set.Entity)) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.userData", set.Entity));
            if (list.Files.All(f => f.Path != set.File))
                throw new PackageRefusedException(DefaultTexts.Format("packageProblem.dataFileMissing", set.Entity, set.File));
        }
        if (list.Kind == PackageKind.Definitions
            && (list.DataSets.Count > 0 || list.Files.Any(f => !f.Path.StartsWith(DefinitionsFolder, StringComparison.Ordinal))))
            throw new PackageRefusedException(DefaultTexts.Text("packageProblem.definitionsOnly"));
    }

    /// <summary>What to do with a verified package: an install needs an empty database; an update needs the version it comes from and a newer target.</summary>
    public static PackagePlan Detect(PackageContent package, DatabaseState db)
    {
        static PackagePlan Refuse(TranslatableText why) => new(PackageAction.Refused, why);
        var list = package.List;
        switch (list.Kind)
        {
            case PackageKind.Install:
                return db.IsEmpty ? new(PackageAction.Install, DefaultTexts.Text("packageProblem.firstInstall"))
                    : Refuse(DefaultTexts.Text("packageProblem.notEmpty"));
            case PackageKind.Update:
                if (db.IsEmpty) return Refuse(DefaultTexts.Text("packageProblem.installFirst"));
                if (list.From is not { } from) return Refuse(DefaultTexts.Text("packageProblem.fromVersion"));
                if (!string.Equals(db.ProductVersion, from.Product, StringComparison.Ordinal))
                    return Refuse(DefaultTexts.Format("packageProblem.otherVersion", from.Product, db.ProductVersion ?? "?"));
                if (VersionOrder.Compare(list.Product, from.Product) <= 0) return Refuse(DefaultTexts.Text("packageProblem.notNewer"));
                return new(PackageAction.Update, DefaultTexts.Format("packageProblem.update", from.Product, list.Product));
            case PackageKind.Definitions:   // nothing is published; the drafts go through the check and the admin publish of the change set
                if (db.IsEmpty) return Refuse(DefaultTexts.Text("packageProblem.installThenImport"));
                if (list.Definitions.Count == 0) return Refuse(DefaultTexts.Text("packageProblem.noDefinitions"));
                return new(PackageAction.Import, DefaultTexts.Text("packageProblem.import"));
            case PackageKind.Feed:
                if (db.IsEmpty) return Refuse(DefaultTexts.Text("packageProblem.installThenFeed"));
                if (list.DataSets.Count == 0 && list.Definitions.Count == 0) return Refuse(DefaultTexts.Text("packageProblem.nothingToFeed"));
                return db.AppliedPackageHashes.Contains(package.Hash)
                    ? new(PackageAction.Refeed, DefaultTexts.Text("packageProblem.fedBefore"))
                    : new(PackageAction.Feed, DefaultTexts.Text("packageProblem.feed"));
            default:
                return Refuse(DefaultTexts.Text("packageProblem.kindUnknown"));
        }
    }
}
