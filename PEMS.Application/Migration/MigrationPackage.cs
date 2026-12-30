using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Migration;

// One signed package (a zip) carries an install, an update or a feed. The vendor's public keys are configuration (Migrator:TrustedKeys, never a file of the
// repository).

/// <summary>What the package asks for.</summary>
public enum PackageKind { Install, Update, Feed, Definitions }

/// <summary>What the migrator will do after detection (<see cref="Import"/>: the definitions of a definitions package become drafts in the open change
/// set).</summary>
public enum PackageAction { Install, Update, Feed, Refeed, Refused, Import }

public sealed record PackageDataSet(string Entity, string Mode, string File, int Rows);

/// <summary>The manifest of a package: <c>FormatVersion</c> 1, <c>Kind</c>, product versions, the schema level (last migration id the package needs), the
/// shipped definitions, the data sets and the checksums of every other file.</summary>
public sealed record PackageManifest(
    int FormatVersion, PackageKind Kind, string? FromVersion, string ToVersion, string? SchemaLevel,
    IReadOnlyList<string> Definitions, IReadOnlyList<PackageDataSet> DataSets, IReadOnlyDictionary<string, string> Files, string SignerKeyId, string Signature)
{
    public bool IsSigned => !string.IsNullOrWhiteSpace(Signature);
}

/// <summary>The state of the database the detector compares the package with.</summary>
public sealed record DatabaseState(bool IsEmpty, string? ProductVersion, string? SchemaLevel, IReadOnlySet<string> AppliedPackageHashes);

/// <summary>The answer: the action, why, and (for a refusal) the reason in plain words.</summary>
public sealed record PackagePlan(PackageAction Action, TranslatableText Reason, string PackageHash, PackageManifest? Manifest);

/// <summary>The public keys the migrator trusts: key id to the public key (SubjectPublicKeyInfo, base64).</summary>
public sealed record TrustedKeys(IReadOnlyDictionary<string, string> PublicKeys);

/// <summary>A package that is not accepted; the reason in every language, the message of the exception in English.</summary>
public sealed class PackageRefusedException(TranslatableText reason) : Exception(DefaultTexts.In(reason, "en"))
{
    public TranslatableText Reason { get; } = reason;
}

public static class MigrationPackage
{
    public const string ManifestName = "manifest.json";
    /// <summary>The folder of the definition files of every kind of package: one exported item (kind, key, app, title, description, payload, content hash,
    /// version) per file.</summary>
    public const string DefinitionsFolder = "definitions/";
    private const long MaxEntryBytes = 200L * 1024 * 1024;

    /// <summary>The bytes the vendor signs: the manifest with the <c>signature</c> property removed, written compact in its own property order.</summary>
    public static byte[] SignedBytes(string manifestJson)
    {
        var node = JsonNode.Parse(manifestJson) as JsonObject ?? throw new PackageRefusedException(DefaultTexts.Text("packageProblem.manifestNotObject"));
        node.Remove("signature");
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>Reads and verifies a package: the zip shape, the manifest, the signature against the trusted keys, the checksum of every file, and no file the
    /// manifest does not list. Throws <see cref="PackageRefusedException"/> for anything wrong.</summary>
    public static (PackageManifest Manifest, IReadOnlyDictionary<string, byte[]> Files, string PackageHash) Read(byte[] package, TrustedKeys trust)
    {
        var entries = Unzip(package);

        if (!entries.TryGetValue(ManifestName, out var manifestBytes)) throw new PackageRefusedException(DefaultTexts.Text("packageProblem.noManifest"));
        var manifestJson = Encoding.UTF8.GetString(manifestBytes);
        var manifest = ParseManifest(manifestJson);

        if (manifest.IsSigned) CheckSignature(manifest, manifestJson, trust);

        foreach (var (path, expected) in manifest.Files)
        {
            if (!entries.TryGetValue(path, out var bytes)) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileMissing", path));
            if (!string.Equals(Hash(bytes), expected, StringComparison.OrdinalIgnoreCase))
                throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileChanged", path));
        }
        foreach (var path in entries.Keys.Where(k => k != ManifestName))
            if (!manifest.Files.ContainsKey(path)) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileNotListed", path));
        foreach (var ds in manifest.DataSets)
            if (!manifest.Files.ContainsKey(ds.File))
                throw new PackageRefusedException(DefaultTexts.Format("packageProblem.dataFileMissing", ds.Entity, ds.File));

        return (manifest, entries.Where(e => e.Key != ManifestName).ToDictionary(e => e.Key, e => e.Value), Hash(manifestBytes));
    }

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
                if (e.FullName.Contains("..") || e.FullName.StartsWith('/') || e.FullName.Contains('\\'))
                    throw new PackageRefusedException(DefaultTexts.Format("packageProblem.fileName", e.FullName));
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

    private static void CheckSignature(PackageManifest manifest, string manifestJson, TrustedKeys trust)
    {
        if (trust.PublicKeys.Count == 0)
            throw new PackageRefusedException(DefaultTexts.Text("packageProblem.noKey"));
        if (!trust.PublicKeys.TryGetValue(manifest.SignerKeyId, out var publicKey))
            throw new PackageRefusedException(DefaultTexts.Format("packageProblem.signerUnknown", manifest.SignerKeyId));
        if (!VerifySignature(SignedBytes(manifestJson), manifest.Signature, publicKey))
            throw new PackageRefusedException(DefaultTexts.Text("packageProblem.signature"));
    }

    public static PackageManifest ParseManifest(string json)
    {
        JsonObject root;
        try { root = JsonNode.Parse(json) as JsonObject ?? throw new PackageRefusedException(DefaultTexts.Text("packageProblem.manifestNotObject")); }
        catch (JsonException) { throw new PackageRefusedException(DefaultTexts.Text("packageProblem.manifestNotJson")); }

        var format = root["formatVersion"]?.GetValue<int>() ?? 0;
        if (format != 1) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.format", format));
        var kindText = root["kind"]?.GetValue<string>();
        if (!Enum.TryParse<PackageKind>(kindText, ignoreCase: true, out var kind) || int.TryParse(kindText, out _))
            throw new PackageRefusedException(DefaultTexts.Format("packageProblem.kind", kindText));
        var to = root["toVersion"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(to)) throw new PackageRefusedException(DefaultTexts.Text("packageProblem.noVersion"));
        var signer = root["signerKeyId"]?.GetValue<string>();
        var signature = root["signature"]?.GetValue<string>();
        var signed = !string.IsNullOrWhiteSpace(signer) && !string.IsNullOrWhiteSpace(signature);
        // only a definitions package may be unsigned
        if (!signed && kind != PackageKind.Definitions) throw new PackageRefusedException(DefaultTexts.Text("packageProblem.notSigned"));
        if (!signed) { signer = ""; signature = ""; }

        var definitions = (root["definitions"] as JsonArray)?.Select(n => n!.GetValue<string>()).ToList() ?? [];
        var dataSets = (root["dataSets"] as JsonArray)?.Select(n =>
        {
            var o = n as JsonObject ?? throw new PackageRefusedException(DefaultTexts.Text("packageProblem.dataSetShape"));
            var mode = o["mode"]?.GetValue<string>() ?? "";
            if (mode is not ("append" or "overwrite" or "merge"))
                throw new PackageRefusedException(DefaultTexts.Format("packageProblem.dataSetMode", mode));
            return new PackageDataSet(o["entity"]?.GetValue<string>() ?? "", mode, o["file"]?.GetValue<string>() ?? "", o["rows"]?.GetValue<int>() ?? 0);
        }).ToList() ?? [];
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root["files"] is JsonObject fo) foreach (var p in fo) files[p.Key] = p.Value!.GetValue<string>();

        if (kind == PackageKind.Definitions && (dataSets.Count > 0 || files.Keys.Any(f => !f.StartsWith(DefinitionsFolder, StringComparison.Ordinal))))
            throw new PackageRefusedException(DefaultTexts.Text("packageProblem.definitionsOnly"));
        return new PackageManifest(format, kind, root["fromVersion"]?.GetValue<string>(), to, root["schemaLevel"]?.GetValue<string>(), definitions, dataSets,
            files, signer!, signature!);
    }

    private static bool VerifySignature(byte[] data, string signatureBase64, string publicKeyBase64)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return key.VerifyData(data, Convert.FromBase64String(signatureBase64), HashAlgorithmName.SHA256);
        }
        catch (Exception e) when (e is CryptographicException or FormatException) { return false; }
    }

    /// <summary>What to do with a verified package: an install needs an empty database; an update needs the version it comes from and a newer target.</summary>
    public static PackagePlan Detect(PackageManifest manifest, string packageHash, DatabaseState db)
    {
        PackagePlan Refuse(TranslatableText why) => new(PackageAction.Refused, why, packageHash, manifest);
        switch (manifest.Kind)
        {
            case PackageKind.Install:
                return db.IsEmpty ? new(PackageAction.Install, DefaultTexts.Text("packageProblem.firstInstall"), packageHash, manifest)
                    : Refuse(DefaultTexts.Text("packageProblem.notEmpty"));
            case PackageKind.Update:
                if (db.IsEmpty) return Refuse(DefaultTexts.Text("packageProblem.installFirst"));
                if (string.IsNullOrWhiteSpace(manifest.FromVersion)) return Refuse(DefaultTexts.Text("packageProblem.fromVersion"));
                if (!string.Equals(db.ProductVersion, manifest.FromVersion, StringComparison.Ordinal))
                    return Refuse(DefaultTexts.Format("packageProblem.otherVersion", manifest.FromVersion, db.ProductVersion ?? "?"));
                if (CompareVersions(manifest.ToVersion, manifest.FromVersion) <= 0) return Refuse(DefaultTexts.Text("packageProblem.notNewer"));
                return new(PackageAction.Update, DefaultTexts.Format("packageProblem.update", manifest.FromVersion, manifest.ToVersion), packageHash, manifest);
            case PackageKind.Definitions:   // nothing is published; the drafts go through the check and the admin publish of the change set
                if (db.IsEmpty) return Refuse(DefaultTexts.Text("packageProblem.installThenImport"));
                if (manifest.Definitions.Count == 0) return Refuse(DefaultTexts.Text("packageProblem.noDefinitions"));
                return new(PackageAction.Import,
                    DefaultTexts.Text("packageProblem.import"), packageHash,
                    manifest);
            case PackageKind.Feed:
                if (db.IsEmpty) return Refuse(DefaultTexts.Text("packageProblem.installThenFeed"));
                if (manifest.DataSets.Count == 0 && manifest.Definitions.Count == 0) return Refuse(DefaultTexts.Text("packageProblem.nothingToFeed"));
                return db.AppliedPackageHashes.Contains(packageHash)
                    ? new(PackageAction.Refeed, DefaultTexts.Text("packageProblem.fedBefore"), packageHash, manifest)
                    : new(PackageAction.Feed, DefaultTexts.Text("packageProblem.feed"), packageHash, manifest);
            default:
                return Refuse(DefaultTexts.Text("packageProblem.kindUnknown"));
        }
    }

    /// <summary>Compares dotted numeric versions (1.10.2 &gt; 1.9); a part that is not a number compares as text.</summary>
    public static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.');
        var pb = b.Split('.');
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var x = i < pa.Length ? pa[i] : "0";
            var y = i < pb.Length ? pb[i] : "0";
            var c = long.TryParse(x, out var nx) && long.TryParse(y, out var ny) ? nx.CompareTo(ny) : string.CompareOrdinal(x, y);
            if (c != 0) return c;
        }
        return 0;
    }
}

/// <summary>Builds and signs a package.</summary>
public static class MigrationPackageBuilder
{
    public static byte[] Build(PackageKind kind, string? fromVersion, string toVersion, string? schemaLevel, IReadOnlyList<string> definitions,
        IReadOnlyList<PackageDataSet> dataSets, IReadOnlyDictionary<string, byte[]> files, string? signerKeyId, ECDsa? privateKey)
    {
        var signed = !string.IsNullOrWhiteSpace(signerKeyId) && privateKey is not null;
        if (!signed && kind != PackageKind.Definitions)
            throw new ArgumentException("Only a definitions package may be built without a signing key.", nameof(privateKey));
        var manifest = new JsonObject
        {
            ["formatVersion"] = 1,
            ["kind"] = kind.ToString().ToLowerInvariant(),
            ["fromVersion"] = fromVersion,
            ["toVersion"] = toVersion,
            ["schemaLevel"] = schemaLevel,
            ["definitions"] = new JsonArray(definitions.Select(d => (JsonNode?)JsonValue.Create(d)).ToArray()),
            ["dataSets"] = new JsonArray(dataSets.Select(d => (JsonNode?)new JsonObject { ["entity"] = d.Entity, ["mode"] = d.Mode, ["file"] = d.File,
                ["rows"] = d.Rows }).ToArray()),
            ["files"] = new JsonObject(files.OrderBy(f => f.Key, StringComparer.Ordinal)
                .Select(f => KeyValuePair.Create(f.Key, (JsonNode?)JsonValue.Create(MigrationPackage.Hash(f.Value))))),
        };
        if (signed)
        {
            manifest["signerKeyId"] = signerKeyId;
            manifest["signature"] = Convert.ToBase64String(privateKey!.SignData(MigrationPackage.SignedBytes(manifest.ToJsonString()),
                HashAlgorithmName.SHA256));
        }

        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] bytes) { using var s = zip.CreateEntry(name).Open(); s.Write(bytes); }
            Add(MigrationPackage.ManifestName, Encoding.UTF8.GetBytes(manifest.ToJsonString()));
            foreach (var f in files) Add(f.Key, f.Value);
        }
        return output.ToArray();
    }
}
