using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Migration;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Api.V1;

namespace PEMS.Web.Services;

/// <summary>The one service of definition packages; see <see cref="IDefinitionPackages"/>. Scoped: it shares the request's database context.</summary>
public sealed class DefinitionPackages(IConfiguration configuration, IDefinitionService definitions, PEMSDbContext db)
    : IDefinitionPackages
{
    /// <summary>The end of the name of an exported definitions package.</summary>
    public const string FileSuffix = ".pems-definitions.zip";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The version of this product (the <c>toVersion</c> of a definitions package; the migrator center compares an update with it).</summary>
    public static string ProductVersion => typeof(IMigratorCenter).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>The vendor's public keys of the configuration <c>Migrator:TrustedKeys</c> (key id to public key, base64), never a file of the
    /// repository.</summary>
    public static TrustedKeys TrustedKeysOf(IConfiguration configuration) =>
        new(configuration.GetSection("Migrator:TrustedKeys").GetChildren().Where(c => !string.IsNullOrWhiteSpace(c.Value))
            .ToDictionary(c => c.Key, c => c.Value!, StringComparer.Ordinal));

    /// <summary>The text of the action results in both languages.</summary>
    public static TranslatableText Text(PackageText text) => TranslatableText.Of(("en", text.En), ("fa", text.Fa));

    public async Task<DefinitionItems> CollectAsync(IReadOnlyList<DefinitionVersionRef> versions, CancellationToken ct = default)
    {
        var items = new List<DefinitionPackageItem>();
        var rows = new Dictionary<int, int?>();
        foreach (var v in versions)
        {
            // a part leaves as the definition that holds it, once: only a whole definition can come in
            if (await ServedDefinitions.FindAsync(definitions, v.Reference, drafts: false, ct) is not { } served)
                return new(items, PackageText.Of("package.definitionDoesNotExist", v.Reference));
            if (!rows.TryAdd(served.Row.Id, v.Version))
            {
                if (rows[served.Row.Id] == v.Version) continue;
                return new(items,
                    PackageText.Of("package.askedInTwoVersions", v.Reference));
            }
            var exported = await definitions.ExportAsync(served.Row.Id, v.Version, ct);
            if (!exported.Success || exported.Value!.Items.Count == 0)
                return new(items, v.Version is { } n
                    ? PackageText.Of("package.versionNoLongerExists", n, v.Reference)
                    : PackageText.Of("package.definitionNoPublishedVersion", v.Reference));
            items.AddRange(exported.Value.Items);
        }
        return new(items, null);
    }

    public IReadOnlyDictionary<string, byte[]> Files(IReadOnlyList<DefinitionPackageItem> items)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var number = (files.Count + 1).ToString("D4", CultureInfo.InvariantCulture);
            files[$"{MigrationPackage.DefinitionsFolder}{number}-{item.AppKey}.{item.Kind}.{item.Key}.json"] = JsonSerializer.SerializeToUtf8Bytes(item, Json);
        }
        return files;
    }

    /// <summary>The name of a definition in the manifest's <c>definitions</c> list.</summary>
    public static string ManifestName(DefinitionPackageItem item) => $"{item.Kind}/{item.Key}";

    public async Task<DefinitionPackageDownload> ExportAsync(IReadOnlyList<DefinitionVersionRef> versions, string fileStem, CancellationToken ct = default)
    {
        var collected = await CollectAsync(versions, ct);
        if (!collected.Ok) return new(null, "", collected.Problem);
        if (collected.Items.Count == 0) return new(null, "", PackageText.Of("package.nothingToExport"));
        var bytes = MigrationPackageBuilder.Build(PackageKind.Definitions, null, ProductVersion, null, collected.Items.Select(ManifestName).ToList(), [],
            Files(collected.Items), null, null);
        return new(bytes, fileStem + FileSuffix, null);
    }

    public DefinitionPackageFile Read(byte[] package)
    {
        if (package is null || package.Length == 0) return DefinitionPackageFile.Refused(PackageText.Of("file.fileEmpty"));
        return IsZip(package) ? ReadPackage(package) : ReadOlderJson(package);
    }

    private static bool IsZip(byte[] b) => b.Length >= 4 && b[0] == 0x50 && b[1] == 0x4B && ((b[2] == 0x03 && b[3] == 0x04) || (b[2] == 0x05 && b[3] == 0x06));

    private DefinitionPackageFile ReadPackage(byte[] package)
    {
        try
        {
            var (manifest, files, hash) = MigrationPackage.Read(package, TrustedKeysOf(configuration));
            var items = new List<DefinitionPackageItem>();
            foreach (var (path, bytes) in files.Where(f => f.Key.StartsWith(MigrationPackage.DefinitionsFolder, StringComparison.Ordinal))
                .OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                DefinitionPackageItem? item;
                try { item = JsonSerializer.Deserialize<DefinitionPackageItem>(bytes, Json); }
                catch (JsonException) { item = null; }
                if (item is null || string.IsNullOrWhiteSpace(item.Kind) || string.IsNullOrWhiteSpace(item.Key))
                    return DefinitionPackageFile.Refused(PackageText.Of("package.filePackageNotDefinition", path));
                items.Add(item with
                {
                    AppKey = string.IsNullOrWhiteSpace(item.AppKey) ? "core" : item.AppKey, TitleJson = item.TitleJson ?? "", PayloadJson = item.PayloadJson
                        ?? "", ContentHash = item.ContentHash ?? "",
                });
            }
            return new(manifest, hash, files, items, null);
        }
        catch (PackageRefusedException e)
        {
            var refused = DefaultTexts.Format("package.refused", e.Message);   // the texts are in default-texts.json
            return DefinitionPackageFile.Refused(Both(refused));
        }
    }

    /// <summary>The older definition package, a <c>pems.definitions/1</c> JSON file (the REST export, and the export of the pages before).</summary>
    private static DefinitionPackageFile ReadOlderJson(byte[] package)
    {
        ReadOnlySpan<byte> json = package;
        if (json.StartsWith("\uFEFF"u8)) json = json[3..];   // a byte order mark (written as an escape: the character itself is invisible)
        DefinitionPackageResource? resource;
        try { resource = JsonSerializer.Deserialize<DefinitionPackageResource>(json, Json); }
        catch (JsonException) { resource = null; }
        if (resource is null || resource.Format != DefinitionPackage.CurrentFormat)
            return DefinitionPackageFile.Refused(PackageText.Of("package.unknownFile"));
        return new(null, null, new Dictionary<string, byte[]>(), resource.ToPackage().Items, null);
    }

    public async Task<DefinitionPackageImport> ImportAsync(DefinitionPackageFile package, string actor, CancellationToken ct = default)
    {
        var items = package.Definitions;
        if (items.Count == 0) return new(false, PackageText.Of("package.packageNoDefinitions"));
        var imported = await definitions.ImportAsync(new DefinitionPackage(DefinitionPackage.CurrentFormat, Clock.UtcNow, items),
            actor, package.IsOfVendor, ct);
        if (!imported.Success)
        {
            var first = imported.Errors?.FirstOrDefault();
            var reason = first is null ? imported.Code ?? "refused" : $"{first.Pointer} {first.Message}".Trim();
            return new(false, PackageText.Of("package.definitionsWereNotImported", reason));
        }
        var result = imported.Value!;
        if (result.DefinitionIds.Count == 0) return new(true, Both(DefaultTexts.Text("package.nothingNew")));
        var set = await OpenChangeSetAsync(items, actor, ct);
        var parts = new List<TranslatableText> { DefaultTexts.Format("package.imported", result.Created, result.Updated) };
        if (result.Unchanged > 0) parts.Add(DefaultTexts.Format("package.unchanged", result.Unchanged));
        if (set is { } id) parts.Add(DefaultTexts.Format("package.checkChangeSet", id));
        if (set is null || items.Any(i => !InChangeSet(i))) parts.Add(DefaultTexts.Text("package.publishOthers"));
        string Joined(string lang) => string.Join(" ", parts.Select(p => DefaultTexts.In(p, lang)));
        return new(true, new(Joined("en"), Joined("fa")), result.Created, result.Updated, set);
    }

    private static PackageText Both(TranslatableText text) => new(DefaultTexts.In(text, "en"), DefaultTexts.In(text, "fa"));

    /// <summary>A draft of the core app with a slug address joins its author's open change set (<see cref="ChangeSetTracker"/>); other drafts are published
    /// one by one.</summary>
    private static bool InChangeSet(DefinitionPackageItem item) => item.AppKey == "core" && Slug.TryParseKey(item.Kind, item.Key, out _, out _, out _);

    /// <summary>The open change set the imported drafts joined, or null when none did (no draft of the four kinds, or no change set tables on this
    /// database).</summary>
    private async Task<int?> OpenChangeSetAsync(IReadOnlyList<DefinitionPackageItem> items, string actor, CancellationToken ct)
    {
        if (!items.Any(InChangeSet) || !db.Database.IsSqlServer()) return null;
        try { return await ChangeSetTables.ReadyAsync(db, ct) ? await ChangeSetTables.OpenSetOfAsync(db, actor, ct) : null; }
        catch (DbException) { return null; }
    }
}
