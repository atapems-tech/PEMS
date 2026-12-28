using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

/// <summary>
/// Models and flows that have a new key (<c>core.vendor</c> is <c>supply.vendor</c>): one entry of <c>moved-keys.json</c>, a name and the old keys with the
/// new ones; null for a model the product gives no more, which is only taken out of publication (its table and rows stay). The definitions keep their rows,
/// versions and changes. Everything stored that names an old key names the new one after it: the customer's definitions, the own table and view of the model,
/// the steps and history of its records, rights, grants, references, links. The way back is the same with the keys turned round
/// (<see cref="ConversionStep"/>).
/// </summary>
public sealed class MovedKeysStep : ConversionStep
{
    private readonly Dictionary<string, string> _keys;
    private readonly HashSet<string> _gone;

    // the key where it stands alone or before a dot or a slash, never as the beginning of a longer slug
    private readonly Regex? _named;

    public MovedKeysStep(string name, IReadOnlyDictionary<string, string?> keys) : base(name)
    {
        _keys = keys.Where(k => k.Value is not null).ToDictionary(k => k.Key, k => k.Value!, StringComparer.Ordinal);
        _gone = keys.Where(k => k.Value is null).Select(k => k.Key).ToHashSet(StringComparer.Ordinal);
        if (_keys.Count > 0)
            _named = new(@"(?<![\w-])(" + string.Join('|', _keys.Keys.OrderByDescending(k => k.Length)
                .Select(k => Regex.Escape(k).Replace(@"\.", "[./]", StringComparison.Ordinal))) + @")(?![\w-])", RegexOptions.CultureInvariant);
    }

    /// <summary>The moves of this version, in their order.</summary>
    public static IReadOnlyList<MovedKeysStep> All()
    {
        using var stream = typeof(MovedKeysStep).Assembly.GetManifestResourceStream("PEMS.Persistence.moved-keys.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string?>>>(stream)!.Select(m => new MovedKeysStep(m.Key, m.Value)).ToList();
    }

    /// <summary>The text with the new keys, as keys and as addresses.</summary>
    public string Read(string text)
        => _named?.Replace(text, m => m.Value.Contains('/') ? _keys[m.Value.Replace('/', '.')].Replace('.', '/') : _keys[m.Value]) ?? text;

    protected override async Task<string> ConvertAsync(CancellationToken ct)
    {
        var moved = await DefinitionsAsync(ct);
        await SwitchedOffAsync(ct);
        if (_keys.Count == 0 || !Db.Database.IsSqlServer()) return $"{moved} definition(s) read.";
        var places = 0;
        foreach (var (old, now) in _keys) await TableAsync(Address(old), Address(now), ct);
        var columns = await ColumnsAsync(ct);   // the moved tables by their new name
        foreach (var (old, now) in _keys)
        {
            var (from, to) = (Address(old), Address(now));
            // a table that names the module and the model in two columns
            foreach (var table in columns.Where(t => t.Columns.Contains("module") && t.Columns.Contains("model")))
                places += await DoAsync($"UPDATE {table.Name} SET [module] = @new, [model] = @named WHERE [module] = @old AND [model] = @was;",
                    $"UPDATE {table.Name} SET [module] = @old, [model] = @was WHERE [module] = @new AND [model] = @named;",
                    [("new", to.Module), ("named", to.Slug), ("old", from.Module), ("was", from.Slug)], ct);
            places += await DoAsync(ChangeSetSql("@old", "@was", "@new", "@named"), ChangeSetSql("@new", "@named", "@old", "@was"),
                [("new", to.Module), ("named", to.Slug), ("old", from.Module), ("was", from.Slug)], ct);
        }
        foreach (var table in columns)
            foreach (var column in await NamingAsync(table.Name, table.Columns, ct))
                foreach (var (old, now) in _keys)
                    foreach (var (was, given) in new[] { (old, now), ("/" + old, "/" + now), (":" + old, ":" + now),
                        ("/" + old.Replace('.', '/'), "/" + now.Replace('.', '/')) })
                        while (await DoAsync(TextSql(table.Name, column, was, given), TextSql(table.Name, column, given, was), [], ct) is > 0 and var rows)
                            places += rows;   // one place in each value at a time
        return $"{_keys.Count} key(s): {moved} definition(s) read, {places} stored place(s) renamed.";
    }

    /// <summary>A moved definition follows the switch of its new module: told when that one is off.</summary>
    private async Task SwitchedOffAsync(CancellationToken ct)
    {
        var modules = _keys.Values.Select(k => Address(k).Module).Distinct(StringComparer.Ordinal).ToList();
        foreach (var module in await Db.Definitions.AsNoTracking().Where(d => d.Kind == DefinitionSections.Module && modules.Contains(d.Key)
            && d.PublishedVersion != null).Select(d => new { d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct))
            if (ServedDefinitions.Parse(module.PayloadJson)?["module"]?["enabled"] is JsonValue on && on.TryGetValue<bool>(out var enabled) && !enabled)
                Log?.LogWarning("Conversion {Step}: the module {Module} is switched off, so {Keys} are not shown until it is switched on.", Name, module.Key,
                    string.Join(", ", _keys.Values.Where(k => Address(k).Module == module.Key)));
    }

    private static (string Module, string Slug) Address(string key) => (key[..key.IndexOf('.')], key[(key.IndexOf('.') + 1)..]);

    /// <summary>The rows of the moved definitions, and what the definitions of the customer say.</summary>
    private async Task<int> DefinitionsAsync(CancellationToken ct)
    {
        var old = _keys.Keys.Concat(_gone).ToList();
        var rows = await Db.Definitions.Include(d => d.Versions).Where(d => old.Contains(d.Key) || _keys.Count > 0 && (d.IsCustomized
            || d.Origin == DefinitionOrigin.Customer
            || d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated))).ToListAsync(ct);
        foreach (var def in rows.Where(d => d.Kind == DefinitionSections.Model && _gone.Contains(d.Key) && d.PublishedVersionId is not null))
            if (def.IsCustomized || def.Origin == DefinitionOrigin.Customer)
                Log?.LogWarning("Conversion {Step}: the product gives the model {Key} no more; the changed one stays published.", Name, def.Key);
            else Unpublish(def);
        foreach (var def in rows)
        {
            foreach (var version in def.Versions) Rewrite(def, version);
            if (DefinitionSections.IsContainerKind(def.Kind) && Read(def.Key) is var key && key != def.Key) (def.Key, def.Revision) = (key, def.Revision + 1);
        }
        await SaveAsync(ct);
        return rows.Count;
    }

    private void Rewrite(Definition def, DefinitionVersion version)
    {
        if (ServedDefinitions.Parse(version.PayloadJson) is not { } payload) return;
        if (_keys.TryGetValue(def.Key, out var now) && payload[def.Kind] is JsonObject head)
        {
            var (from, to) = (Address(def.Key), Address(now));
            if (Str(head["module"]) == from.Module) head["module"] = to.Module;
            if (Str(head["slug"]) == from.Slug) head["slug"] = to.Slug;
        }
        // a module lists its models: the moved ones are listed by their new one
        if (def.Kind == DefinitionSections.Module && (payload["contents"] as JsonObject)?["models"] is JsonArray listed)
            foreach (var gone in listed.Where(m => Str(m) is { } key && _keys.ContainsKey(key)).ToList()) listed.Remove(gone);
        var text = DefinitionService.Canonical(Read(payload.ToJsonString()));
        if (text == version.PayloadJson) return;
        version.PayloadJson = text;
        version.ContentHash = DefinitionService.Hash(text);
        version.Revision++;
    }

    /// <summary>The own table of a model moves with its rows, ids and indexes; the view over two old tables is made again by the start.</summary>
    private async Task TableAsync((string Module, string Slug) from, (string Module, string Slug) to, CancellationToken ct)
    {
        await DoAsync(MoveSql(from, to), MoveSql(to, from), [], ct);
        await DoAsync($"IF OBJECT_ID(N'[{from.Module}].[{from.Slug}]', N'V') IS NOT NULL EXEC(N'DROP VIEW [{from.Module}].[{from.Slug}]');",
            $"IF OBJECT_ID(N'[{to.Module}].[{to.Slug}]', N'V') IS NOT NULL EXEC(N'DROP VIEW [{to.Module}].[{to.Slug}]');", [], ct);
    }

    private static string MoveSql((string Module, string Slug) from, (string Module, string Slug) to)
        => $"IF OBJECT_ID(N'[{from.Module}].[{from.Slug}]', N'U') IS NOT NULL AND OBJECT_ID(N'[{to.Module}].[{to.Slug}]') IS NULL BEGIN "
            + (from.Module == to.Module ? "" : $"IF SCHEMA_ID(N'{to.Module}') IS NULL EXEC(N'CREATE SCHEMA [{to.Module}]'); "
                + $"EXEC(N'ALTER SCHEMA [{to.Module}] TRANSFER [{from.Module}].[{from.Slug}]'); ")
            + (from.Slug == to.Slug ? "" : $"EXEC sys.sp_rename N'[{to.Module}].[{from.Slug}]', N'{to.Slug}'; ") + "END;";

    // a version in a change set names its model or flow by module and slug
    private static string ChangeSetSql(string module, string slug, string newModule, string newSlug)
        => $"IF OBJECT_ID(N'{ChangeSetTables.VersionTable}', N'U') IS NOT NULL UPDATE {ChangeSetTables.VersionTable} SET [module] = {newModule}, [slug] = {newSlug} "
            + $"WHERE [kind] IN (N'model', N'flow') AND [module] = {module} AND [slug] = {slug};";

    private sealed record TextTable(string Name, IReadOnlyList<string> Columns);

    /// <summary>The tables with their short text columns: a key, a reference (<c>core.vendor/12</c>) or a link stands in one. The long ones hold definitions
    /// (read by <see cref="DefinitionsAsync"/>), files, logs and texts of people, and stay as they are.</summary>
    private async Task<List<TextTable>> ColumnsAsync(CancellationToken ct)
        => (await AdminDb.RowsAsync(Db, "SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(t.name), c.name FROM sys.columns c INNER JOIN sys.tables t ON t.object_id "
            + "= c.object_id INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE c.system_type_id IN (167, 231) AND c.max_length BETWEEN 10 AND 8000 "
            + "AND c.is_computed = 0 AND t.name NOT IN (N'Definitions', N'ConversionUndo', N'AppliedPackages', N'__EFMigrationsHistory') ORDER BY 1, c.column_id;",
            [], ct))
            .GroupBy(r => (string)r[0]!, r => (string)r[1]!).Select(g => new TextTable(g.Key, g.ToList())).ToList();

    private async Task<List<string>> NamingAsync(string table, IReadOnlyList<string> columns, CancellationToken ct)
    {
        var modules = _keys.Keys.Select(k => Address(k).Module).Distinct(StringComparer.Ordinal).ToList();
        string Has(string column) => string.Join(" OR ", modules.Select(m => $"[{column}] COLLATE Latin1_General_BIN2 LIKE N'%{m}[./]%'"));
        var asked = string.Join(", ", columns.Select(c => $"MAX(CASE WHEN {Has(c)} THEN 1 ELSE 0 END)"));
        var found = (await AdminDb.RowsAsync(Db, $"SELECT {asked} FROM {table};", [], ct))[0];
        return columns.Where((_, i) => found[i] is not null && Convert.ToInt32(found[i], CultureInfo.InvariantCulture) == 1).ToList();
    }

    // a key begins the text (core.vendor, core.vendor.read, core.vendor/12); a link or a reference holds it further on
    // (/core/vendor/5, /p/core.vendor?tab=1, core:model:core.vendor)
    private static string TextSql(string table, string column, string old, string now)
    {
        var start = char.IsLetter(old[0]) ? "" : "%";
        var place = $"PATINDEX(N'{start}{old}[./?#&]%', ([{column}] + N'#') COLLATE Latin1_General_BIN2)";
        return $"UPDATE {table} SET [{column}] = STUFF([{column}], {place}, {old.Length}, N'{now}') WHERE {place} > 0;";
    }
}
