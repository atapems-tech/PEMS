using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Numbering;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>The one matcher of code lists (<see cref="ICodeListMatcher"/>), driven by the <c>codeMatchers</c> of the module settings: <c>"name": { "entity":
/// "X", "code": "Code", "name": "Name", "aliases": "ImportAliases", "active": "IsActive", "steps": ["code", "alias", "name", "near"] }</c>. The raw text is
/// trimmed and upper-cased; the steps are tried in order and the first row (by key) that fits wins: <c>code</c> (the code, without case), <c>alias</c> (one
/// of the comma-separated aliases), <c>name</c> (the whole name), <c>near</c> (the text starts with the code, or the name contains the text, or the text
/// contains the name) and <c>contains</c> (the name contains the text). Only the rows whose <c>active</c> property is true are read, once per instance. A
/// matcher whose table or column cannot be found is not defined. Nothing here names a list or a module.</summary>
public sealed class CodeListMatcher(PEMSDbContext db, IDefinitionStore definitions) : ICodeListMatcher
{
    public static readonly IReadOnlySet<string> Steps = new HashSet<string>(CodeListSteps.All, StringComparer.Ordinal);

    private sealed record Row(int Id, string Code, string Name, string Aliases);
    private sealed record Loaded(IReadOnlyList<string> Steps, IReadOnlyList<Row> Rows);

    private IReadOnlyDictionary<string, JsonNode>? _specs;
    private readonly Dictionary<string, Loaded?> _loaded = new(StringComparer.Ordinal);

    public async Task<bool> IsDefinedAsync(string key, CancellationToken ct = default) => await LoadAsync(key, ct) is not null;

    public async Task<CodeListMatch?> MatchAsync(string key, string? raw, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(raw) || await LoadAsync(key, ct) is not { } list) return null;
        var normalized = raw.Trim().ToUpperInvariant();
        foreach (var step in list.Steps)
        {
            var row = list.Rows.FirstOrDefault(r => step switch
            {
                "code" => r.Code.Equals(normalized, StringComparison.OrdinalIgnoreCase),
                "alias" => r.Aliases.Length > 0 && r.Aliases.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Any(a => a.Equals(normalized, StringComparison.OrdinalIgnoreCase)),
                "name" => r.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase),
                "near" => CodeListSteps.Near(r.Code, r.Name, normalized),
                "contains" => r.Name.Length > 0 && r.Name.ToUpperInvariant().Contains(normalized),
                _ => false,
            });
            if (row is not null) return new CodeListMatch(row.Id, row.Code);
        }
        return null;
    }

    private async Task<Loaded?> LoadAsync(string key, CancellationToken ct)
    {
        if (_loaded.TryGetValue(key, out var done)) return done;
        _specs ??= await ModuleSettings.NodesAsync(definitions, ModuleSettings.CodeMatchers, ct);
        Loaded? loaded = null;
        if (_specs.TryGetValue(key, out var node) && node is JsonObject spec && Word(spec["entity"]) is { } entity && Word(spec["code"]) is { } code
            && Word(spec["name"]) is { } name)
        {
            var steps = (spec["steps"] as JsonArray ?? []).Select(Str).OfType<string>().Where(Steps.Contains).ToList();
            if (steps.Count > 0 && await db.TableAsync(entity, ct) is { Table.Key: not null } table
                && await ReadAsync(table, code, name, Word(spec["aliases"]), Word(spec["active"]), ct) is { } rows) loaded = new Loaded(steps, rows);
        }
        return _loaded[key] = loaded;
    }

    private static async Task<IReadOnlyList<Row>?> ReadAsync(TableRows table, string code, string name, string? aliases, string? active, CancellationToken ct)
    {
        var asked = new[] { code, name, aliases, active }.OfType<string>().ToList();
        if (!asked.All(table.Columns.ContainsKey) || active is not null && table.Columns[active].Type != typeof(bool)) return null;
        var rows = await table.ReadAsync(asked, new Dictionary<string, object?>(), ct);
        string Text(Dictionary<string, object?> row, string? column)
            => column is null ? "" : Convert.ToString(row[column], CultureInfo.InvariantCulture) ?? "";
        return rows.Where(r => active is null || (bool)r[active]!)
            .Select(r => new Row(table.KeyOf(r), Text(r, code), Text(r, name), Text(r, aliases))).ToList();
    }
}
