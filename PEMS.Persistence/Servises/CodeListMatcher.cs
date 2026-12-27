using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Numbering;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>
/// SCRUM-1250 (wave 2g): the one matcher of code lists (<see cref="ICodeListMatcher"/>), driven by the <c>codeMatchers</c> of the module settings:
/// <c>"name": { "entity": "X", "code": "Code", "name": "Name", "aliases": "ImportAliases", "active": "IsActive", "steps": ["code", "alias", "name", "near"]
/// }</c>. The raw text is trimmed and upper-cased; the steps are tried in order and the first row (by key) that fits wins: <c>code</c> (the code, without
/// case), <c>alias</c> (one of the comma-separated aliases), <c>name</c> (the whole name), <c>near</c> (the text starts with the code, or the name contains
/// the text, or the text contains the name) and <c>contains</c> (the name contains the text). Only the rows whose <c>active</c> property is true are read,
/// once per instance. A matcher whose entity or property cannot be found is not defined. Nothing here names a list or a module.
/// </summary>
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
        if (_specs.TryGetValue(key, out var node) && node is JsonObject spec && Str(spec["entity"]) is { } entity && Str(spec["code"]) is { } code
            && Str(spec["name"]) is { } name)
        {
            var steps = (spec["steps"] as JsonArray ?? []).Select(Str).OfType<string>().Where(Steps.Contains).ToList();
            var clr = db.Model.GetEntityTypes().FirstOrDefault(e => e.ClrType.Name == entity && !e.HasSharedClrType)?.ClrType;
            if (clr is not null && steps.Count > 0 && db.Model.FindEntityType(clr)?.FindPrimaryKey() is { Properties: [{ ClrType: var keyType } keyProperty] }
                && keyType == typeof(int))
            {
                var task = (Task<IReadOnlyList<Row>?>)typeof(CodeListMatcher)
                    .GetMethod(nameof(ReadAsync), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(clr)
                    .Invoke(this, [keyProperty.Name, code, name, Str(spec["aliases"]), Str(spec["active"]), ct])!;
                if (await task is { } rows) loaded = new Loaded(steps, rows);
            }
        }
        return _loaded[key] = loaded;
    }

    private async Task<IReadOnlyList<Row>?> ReadAsync<T>(string key, string code, string name, string? aliases, string? active, CancellationToken ct) where T
        : class
    {
        PropertyInfo? Of(string? property) => property is not null && typeof(T).GetProperty(property) is { } found && !found.IsSecret() ? found : null;
        if (Of(key) is not { } keyInfo || Of(code) is not { } codeInfo || Of(name) is not { } nameInfo) return null;
        var aliasInfo = Of(aliases);
        var activeInfo = Of(active);
        if (aliases is not null && aliasInfo is null || active is not null && (activeInfo is null || activeInfo.PropertyType != typeof(bool))) return null;
        var rows = await db.Set<T>().AsNoTracking().ToListAsync(ct);
        return rows.Where(r => activeInfo is null || (bool)activeInfo.GetValue(r)!)
            .Select(r => new Row(Convert.ToInt32(keyInfo.GetValue(r)), codeInfo.GetValue(r)?.ToString() ?? "", nameInfo.GetValue(r)?.ToString() ?? "",
                aliasInfo?.GetValue(r)?.ToString() ?? ""))
            .OrderBy(r => r.Id).ToList();
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
