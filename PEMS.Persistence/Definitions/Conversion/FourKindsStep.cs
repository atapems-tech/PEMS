using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

/// <summary>
/// The definitions of a customer as rows of the four kinds (model, module, flow, screen) in the words of this version. A row of the product nobody changed is
/// left: this version ships it anew. A page, form or right that had a row of its own becomes a part of a definition, with its open draft; its old row is taken
/// out of publication and stays. What cannot be carried is logged.
/// </summary>
public sealed class FourKindsStep() : ConversionStep("four-kinds")
{
    private const string Told = "Converted to the four kinds";

    // the kinds without a place in a definition
    private static readonly HashSet<string> Gone = new(StringComparer.Ordinal) { "record-type", "route", "help-article" };

    private readonly List<string> _lost = [];

    protected override async Task<string> ConvertAsync(CancellationToken ct)
    {
        _lost.Clear();
        var names = await NamesAsync(ct);
        var rows = await RowsAsync(d => DefinitionSections.ContainerKinds.Contains(d.Kind), ct);
        if (!await Db.Definitions.AnyAsync(d => d.Kind == DefinitionSections.Module && d.PublishedVersionId != null, ct))
            throw new InvalidOperationException("This database is older than the version before this one. Start that version once on it, then this one.");
        await MovedTablesAsync(names, ct);
        foreach (var def in rows)
            foreach (var version in def.Versions) Rewrite(def, version, names);
        await SaveAsync(ct);

        var old = await RowsAsync(d => !DefinitionSections.ContainerKinds.Contains(d.Kind), ct);
        var index = await DefinitionStore.BuildSectionsAsync(Db, ct);
        var carried = 0;
        foreach (var target in old.Select(d => (Row: d, Into: IntoOf(d, index))).Where(t => t.Into is not null).GroupBy(t => t.Into!.Value))
        {
            await CarryAsync(target.Key, target.Select(t => t.Row).ToList(), names, ct);
            carried += target.Count();
        }
        foreach (var def in old) Unpublish(def);
        await SaveAsync(ct);
        await GrantsAsync(names, ct);
        await BatchesAsync(names, ct);
        if (Db.Database.IsSqlServer()) await DoAsync(ChangeSetSql("@old", "@new"), ChangeSetSql("@new", "@old"), [("old", "workflow"), ("new", "flow")], ct);
        foreach (var line in _lost.Distinct()) Log?.LogWarning("Conversion {Step}: {Line}", Name, line);
        return $"{rows.Count} definition(s) read, {old.Count} old row(s), {carried} carried into a definition, {_lost.Distinct().Count()} line(s) to look at.";
    }

    // a workflow in a change set was of kind workflow
    private static string ChangeSetSql(string kind, string to)
        => $"IF OBJECT_ID(N'{ChangeSetTables.VersionTable}', N'U') IS NOT NULL UPDATE {ChangeSetTables.VersionTable} SET [kind] = {to} WHERE [kind] = {kind};";

    private async Task<StoredNames> NamesAsync(CancellationToken ct)
    {
        var names = new StoredNames { Tables = Db.Model.GetEntityTypes().Select(t => t.ClrType.Name).ToHashSet(StringComparer.Ordinal) };
        foreach (var d in await Db.Definitions.AsNoTracking().Where(d => (d.Kind == DefinitionSections.Model || d.Kind == DefinitionSections.Module)
            && d.PublishedVersion != null).Select(d => new { d.Kind, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct))
            if (ServedDefinitions.Parse(d.PayloadJson) is { } payload) names.Learn(d.Kind, d.Key, payload);
        return names;
    }

    /// <summary>The version before moved the table of every old record type under its model. One that still stands at its old place is refused: this version
    /// would make an empty table beside it.</summary>
    private async Task MovedTablesAsync(StoredNames names, CancellationToken ct)
    {
        if (!Db.Database.IsSqlServer()) return;
        foreach (var (type, key) in names.Types)
        {
            var place = "[" + key.Replace(".", "].[", StringComparison.Ordinal) + "]";
            var old = $"[mod].[{type.Replace('-', '_')}]";
            var rows = await AdminDb.RowsAsync(Db, "SELECT CASE WHEN OBJECT_ID(@p0, N'U') IS NOT NULL AND OBJECT_ID(@p1) IS NULL THEN 1 ELSE 0 END;", [old, place], ct);
            if (rows[0][0] is 1)
                throw new InvalidOperationException($"The records of {key} still stand in {old}. Start the version before this one with the module switched on, "
                    + "solve what it reports of it, then start this one.");
        }
    }

    /// <summary>The rows with something of a customer in them: made or changed by them, or with an open draft. Of the old kinds every published row.</summary>
    private Task<List<Definition>> RowsAsync(System.Linq.Expressions.Expression<Func<Definition, bool>> kinds, CancellationToken ct)
        => Db.Definitions.Include(d => d.Versions).Where(kinds)
            .Where(d => d.IsCustomized || d.Origin == DefinitionOrigin.Customer || !DefinitionSections.ContainerKinds.Contains(d.Kind) && d.PublishedVersionId != null
                || d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated))
            .OrderBy(d => d.DefinitionId).ToListAsync(ct);

    private static bool Open(DefinitionVersion v) => v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated;

    // the versions something reads: the published one, the product's (what a change is compared with) and the draft
    private static bool Served(Definition def, DefinitionVersion v)
        => v.DefinitionVersionId == def.PublishedVersionId || v.DefinitionVersionId == def.ShippedVersionId || Open(v);

    private void Rewrite(Definition def, DefinitionVersion version, StoredNames names)
    {
        if (ServedDefinitions.Parse(version.PayloadJson) is not { } payload) return;
        var where = $"{def.Kind} {def.Key} version {version.VersionNumber}";
        var told = Served(def, version) ? _lost : [];   // of the history nothing is told
        if (!Sectioned(def.Kind, payload))
        {
            var sectioned = new JsonObject();
            if (DefinitionSections.Edit(def.Kind, def.Key, sectioned, DefinitionSections.HeadNames[def.Kind], def.Key, flat => Fill(flat, payload)) is { } problem)
                { told.Add($"{where} is not carried: {problem}"); return; }
            payload = sectioned;
        }
        Write(version, StoredWords.Read(def.Kind, payload, names, new Lines(told, where)));
    }

    private static string? Fill(JsonObject flat, JsonObject with)
    {
        foreach (var (name, value) in with) flat[name] = value?.DeepClone();
        return null;
    }

    /// <summary>Whether a payload of one of the four kinds stands in sections. The first versions stored the head flat: it has a word that is no section, the
    /// settings of a module alone, or the rules of a model as a list.</summary>
    private static bool Sectioned(string kind, JsonObject payload)
        => payload[kind] is JsonObject || payload["rules"] is not JsonArray
            && payload.All(p => DefinitionSections.Sections[kind].Contains(p.Key) || p.Key is "routes" or "help")
            && !(kind == DefinitionSections.Module && payload.Count == 1 && payload.ContainsKey("settings"));

    private static void Write(DefinitionVersion version, JsonObject payload)
    {
        var text = DefinitionService.Canonical(payload.ToJsonString());
        if (text == version.PayloadJson) return;
        version.PayloadJson = text;
        version.ContentHash = DefinitionService.Hash(text);
        version.Revision++;
    }

    private static readonly IReadOnlyList<string> OfModule = ["permission-set", "reference-data", "layout"];

    /// <summary>The definition an old row of a customer goes into, or null when it is only taken out of publication.</summary>
    private (string Kind, string Key, string AppKey)? IntoOf(Definition row, DefinitionSectionIndex index)
    {
        var name = $"{row.Kind} {row.Key}";
        if (!row.IsCustomized && row.Origin == DefinitionOrigin.System && !row.Versions.Any(Open))
        {
            if (index.Find(row.Kind, row.Key, row.AppKey) is null) _lost.Add($"{name}: the product gives it no more.");
            return null;
        }
        if (Gone.Contains(row.Kind)) { _lost.Add($"{name}: this kind is gone; the row stays in the history."); return null; }
        if (index.Find(row.Kind, row.Key, row.AppKey) is { } held)
        {
            // a menu an administrator changed was served in place of the product's; of the other kinds the definition was
            if (row.Kind == MenuSection.Kind || row.Versions.Any(Open)) return (held.ContainerKind, held.ContainerKey, held.ContainerAppKey);
            _lost.Add($"{name}: {held.ContainerKind} {held.ContainerKey} holds it already, and that one is served; the row stays in the history.");
            return null;
        }
        if (DefinitionSections.HeadedBy(row.Kind) is { } own) return (own, row.Key, row.AppKey);
        var module = row.Key.Split('.', '-')[0];
        if (row.Kind == MenuSection.Kind || OfModule.Contains(row.Kind))
            return (DefinitionSections.Module, index.IsContainer(DefinitionSections.Module, module, row.AppKey) ? module : "core", row.AppKey);
        if (DefinitionSections.Contained.Values.Contains(row.Kind)) return (DefinitionSections.Screen, row.Key, row.AppKey);
        _lost.Add($"{name}: no definition holds this kind; the row stays in the history.");
        return null;
    }

    private async Task CarryAsync((string Kind, string Key, string AppKey) into, List<Definition> parts, StoredNames names, CancellationToken ct)
    {
        var (kind, key, appKey) = into;
        var def = Db.Definitions.Local.FirstOrDefault(d => d.Kind == kind && d.Key == key && d.AppKey == appKey)
            ?? await Db.Definitions.Include(d => d.Versions).FirstOrDefaultAsync(d => d.Kind == kind && d.Key == key && d.AppKey == appKey, ct);
        if (def is null)
        {
            def = new Definition { Kind = kind, Key = key, AppKey = appKey, Origin = DefinitionOrigin.Customer, TitleJson = parts[0].TitleJson,
                DescriptionJson = parts[0].DescriptionJson, CreatedAtUtc = DateTime.UtcNow, CreatedBy = parts[0].CreatedBy };
            Db.Definitions.Add(def);
        }
        var published = def.Versions.FirstOrDefault(v => v.DefinitionVersionId == def.PublishedVersionId && def.PublishedVersionId is not null);
        var mine = With(into, published, parts, p => p.Versions.FirstOrDefault(v => v.DefinitionVersionId == p.PublishedVersionId), names);
        DefinitionVersion? next = null;
        if (mine is not null)
        {
            next = Add(def, DefinitionStatus.Published, mine);
            next.PublishedAtUtc = DateTime.UtcNow;
            next.PublishedBy = "system";
        }
        var draft = def.Versions.FirstOrDefault(Open);
        if (With(into, draft ?? next ?? published, parts, p => p.Versions.FirstOrDefault(Open), names) is { } open)
            Write(draft ?? Add(def, DefinitionStatus.Draft, open), open);
        else if (draft is not null && mine is not null && With(into, draft, parts, p => p.Versions.FirstOrDefault(v => v.DefinitionVersionId == p.PublishedVersionId),
            names) is { } both) Write(draft, both);   // the draft was opened before the part came in
        await SaveAsync(ct);
        if (next is null) return;
        if (published is not null) (published.Status, published.RetiredAtUtc) = (DefinitionStatus.Retired, DateTime.UtcNow);
        (def.PublishedVersionId, def.IsCustomized) = (next.DefinitionVersionId, def.Origin == DefinitionOrigin.System);
        def.Revision++;
        await SaveAsync(ct);
    }

    /// <summary>The content of <paramref name="basis"/> with the versions of the parts <paramref name="of"/> gives; null when it gives none.</summary>
    private JsonObject? With((string Kind, string Key, string AppKey) into, DefinitionVersion? basis, IEnumerable<Definition> parts,
        Func<Definition, DefinitionVersion?> of, StoredNames names)
    {
        var payload = basis is null ? [] : ServedDefinitions.Parse(basis.PayloadJson) ?? [];
        var any = false;
        foreach (var part in parts)
        {
            if (of(part) is not { } version || ServedDefinitions.Parse(version.PayloadJson) is not { } flat) continue;
            var where = $"{part.Kind} {part.Key}";
            flat = StoredWords.Read(part.Kind, flat, names, new Lines(_lost, where));
            if (Put(into, payload, part, flat) is { } problem) _lost.Add($"{where} is not carried into {into.Kind} {into.Key}: {problem}");
            else any = true;
        }
        return any ? payload : null;
    }

    private static string? Put((string Kind, string Key, string AppKey) into, JsonObject payload, Definition part, JsonObject flat)
    {
        if (DefinitionSections.HeadedBy(part.Kind) is not null)
            return DefinitionSections.Edit(into.Kind, into.Key, payload, part.Kind, part.Key, head => { head.Clear(); return Fill(head, flat); });
        if (DefinitionSections.Locate(into.Kind, into.Key, payload, part.Kind, part.Key) is { } there)
            return DefinitionSections.Replace(into.Kind, payload, there, flat);
        if (part.Kind == MenuSection.Kind) return "its module has no menu.";
        var section = DefinitionSections.MemberSection(part.Kind);
        if (payload[section] is not JsonObject entries) payload[section] = entries = [];
        var entry = new JsonObject { ["title"] = Json(part.TitleJson), ["description"] = Json(part.DescriptionJson), ["payload"] = flat };
        foreach (var name in new[] { "title", "description" }) if (entry[name] is not JsonObject) entry.Remove(name);
        entries[part.Key] = entry;
        return null;
    }

    private static JsonNode? Json(string? text)
    {
        try { return text is null ? null : JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    private static DefinitionVersion Add(Definition def, DefinitionStatus status, JsonObject payload)
    {
        var text = DefinitionService.Canonical(payload.ToJsonString());
        var version = new DefinitionVersion { Definition = def, VersionNumber = def.Versions.Select(v => v.VersionNumber).DefaultIfEmpty().Max() + 1, Status = status,
            PayloadJson = text, ContentHash = DefinitionService.Hash(text), PayloadSchemaVersion = 2, ChangeSummary = Told, CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "system" };
        def.Versions.Add(version);
        return version;
    }

    /// <summary>A deny stored for the old name of a model or of its options closed them too: it becomes a deny of the new name. An allow of the old name opened
    /// nothing and stays as it is.</summary>
    private async Task GrantsAsync(StoredNames names, CancellationToken ct)
    {
        var grants = await Db.DefinitionGrants.Where(g => g.Effect == "deny" && (g.Kind == "record-type" || g.Kind == "data-source")).ToListAsync(ct);
        foreach (var grant in grants)
        {
            var map = grant.Kind == "record-type" ? names.Types : names.Options;
            if (!map.TryGetValue(grant.DefinitionKey, out var now)) continue;
            var kind = grant.Kind == "record-type" ? DefinitionSections.Model : grant.Kind;
            if (await Db.DefinitionGrants.FirstOrDefaultAsync(g => g.Kind == kind && g.DefinitionKey == now && g.RoleName == grant.RoleName, ct) is { } there)
                there.Effect = "deny";
            else (grant.Kind, grant.DefinitionKey) = (kind, now);
        }
        await SaveAsync(ct);
    }

    /// <summary>An import that is not finished names its register, and in its rows the fields, by their old names.</summary>
    private async Task BatchesAsync(StoredNames names, CancellationToken ct)
    {
        if (!Db.Database.IsSqlServer()) return;
        const string there = "SELECT CASE WHEN COL_LENGTH(N'[core].[staged-import-row]', N'payload-json') IS NULL THEN 0 ELSE 1 END;";
        if ((await AdminDb.RowsAsync(Db, there, [], ct))[0][0] is 1)
            foreach (var row in await AdminDb.RowsAsync(Db, "SELECT r.[id], r.[payload-json], b.[target-record-type] FROM [core].[staged-import-row] r INNER JOIN "
                + "[core].[staged-import-batch] b ON b.[id] = r.[batch] WHERE r.[payload-json] IS NOT NULL;", [], ct))
            {
                if (!names.Types.TryGetValue((string)row[2]!, out var model) || ServedDefinitions.Parse((string)row[1]!) is not { } kept) continue;
                var renamed = names.Fields[model].Where(f => kept.ContainsKey(f.Key) && !kept.ContainsKey(f.Value)).ToList();
                if (renamed.Count == 0) continue;
                foreach (var (old, field) in renamed) (kept[field], _) = (kept[old]?.DeepClone(), kept.Remove(old));
                await ChangeAsync("[core].[staged-import-row]", "[payload-json]", $"[id] = {row[0]}", (string)row[1]!, kept.ToJsonString(), ct);
            }
        foreach (var (was, now) in names.Types)
            foreach (var column in new[] { "target-record-type", "profile-key" })
            {
                string Set(string to, string from) => $"IF COL_LENGTH(N'[core].[staged-import-batch]', N'{column}') IS NOT NULL "
                    + $"EXEC(N'UPDATE [core].[staged-import-batch] SET [{column}] = N''{to}'' WHERE [{column}] = N''{from}''');";
                await DoAsync(Set(now, was), Set(was, now), [], ct);
            }
    }

    /// <summary>The lines of one definition, each with its name.</summary>
    private sealed class Lines(List<string> all, string where) : System.Collections.ObjectModel.Collection<string>
    {
        protected override void InsertItem(int index, string item) => all.Add($"{where}: {item}");
    }
}
