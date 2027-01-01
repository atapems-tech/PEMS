using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using static PEMS.Web.Definitions.DefinitionChecks;

namespace PEMS.Web.Definitions;

// Who may read a few fields of a model without its read right, said once in the model (section access.grants): "grants".

/// <summary>One entry of <c>access.grants</c>: who (a permission or roles) and which fields (none named: every field).</summary>
public sealed record FieldGrant(string? Permission, IReadOnlyList<string> Roles, IReadOnlyList<string> Fields);

public static class RecordFieldGrants
{
    public const string Property = "grants";
    /// <summary><c>"byGrant": true</c> on a list, a choice list, a total, a lookup or a count: only a grant opens it, also when every signed-in user has the
    /// read right of the model.</summary>
    public const string ByGrant = "byGrant";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("model.grant"), SourceInputs = CatalogInputs.Of("model.grant.sources");
    private static readonly Regex RowField = new(@"\brow(?:\.([a-zA-Z][\w]*)|\['([^']+)'\])", RegexOptions.CultureInvariant);

    public static IReadOnlyList<FieldGrant> Parse(JsonNode? node)
        => (node as JsonArray ?? []).OfType<JsonObject>()
            .Select(g => new FieldGrant(Str(g["permission"]), EntityJson.Names(g["roles"]), EntityJson.Names(g["fields"]))).ToList();

    /// <summary>The definition check: each grant names a permission or roles, and fields of the model.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Property] is not { } node) return;
        if (node is not JsonArray { Count: > 0 } grants) { errors.WrongType("/" + Property, "grants is a list of { permission or roles, fields }."); return; }
        for (var i = 0; i < grants.Count; i++)
        {
            var at = $"/{Property}/{i}";
            if (Allowed.Fit(grants[i]) is not { } grant || grant["fields"] is not (null or JsonArray { Count: > 0 })
                || (grant["permission"] is null) == (EntityJson.Names(grant["roles"]).Count == 0))
            { errors.WrongType(at, "A grant is { permission, fields } or { roles, fields }: who reads which fields (every field when fields is left out).");
                continue; }
            RecordAccess.CheckPermission(grant["permission"], at + "/permission", errors);
            RecordFields.CheckNames(EntityJson.Names(grant["fields"]), at + "/fields", errors);
        }
    }

    /// <summary>The gate of a declared source (list, choice list, total): the read gate, and for a reader without every row a grant that covers what the source
    /// reads.</summary>
    public static async Task<(RecordModel? Type, bool May)> GateAsync(IServiceProvider services, IReadOnlyDictionary<string, string?> parameters,
        IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (parameters.GetValueOrDefault(ByGrant) is "true")
        {
            if (await services.GetRequiredService<RecordModelRegistry>().GetAsync(parameters.GetValueOrDefault("model"), ct) is not { } asked)
                return (null, true);
            // a joined list hands its own right on: that right and the grant are both asked
            var own = parameters.Where(p => p.Key != RecordAccess.Permission).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            return await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(parameters.GetValueOrDefault(RecordAccess.Permission), roles, ct)
                && SourceNames(asked, own) is { } read && await CoverAsync(services, asked, read, roles, ct)
                ? (await EveryRowAsync(services, asked, roles, ct), true) : (asked, false);
        }
        var gate = await RecordAccess.ReadGateAsync(services, parameters, roles, ct);
        if (gate.Type is not { Grants.Count: > 0 } type || !string.IsNullOrEmpty(parameters.GetValueOrDefault(RecordAccess.Permission)) || gate.May
            && Open(type, roles))
            return gate;
        return SourceNames(type, parameters) is { } names && await CoverAsync(services, type, names, roles, ct)
            ? (await EveryRowAsync(services, type, roles, ct), true) : gate;
    }

    public static async Task<bool> MayReadAsync(IServiceScopeFactory scopes, IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return (await GateAsync(scope.ServiceProvider, parameters, roles, ct)).May;
    }

    /// <summary>The model as a part of another source reads it (a label, a count): <see cref="RecordAccess.ReaderAsync"/>, and for a reader without every row a
    /// grant that covers <paramref name="names"/>.</summary>
    public static async Task<RecordModel?> ReaderAsync(IServiceProvider services, RecordModel type, JsonObject part, IEnumerable<string> names,
        IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (On(part[ByGrant])) return await CoverAsync(services, type, names, roles, ct) ? await EveryRowAsync(services, type, roles, ct) : null;
        var permission = Str(part[RecordAccess.Permission]);
        var seen = await RecordAccess.ReaderAsync(services, type, permission, roles, ct);
        if (type.Grants.Count == 0 || !string.IsNullOrEmpty(permission) || seen is not null && Open(seen, roles)) return seen;
        return await CoverAsync(services, type, names, roles, ct) ? await EveryRowAsync(services, type, roles, ct) : seen;
    }

    private static async Task<RecordModel> EveryRowAsync(IServiceProvider services, RecordModel type, IReadOnlyCollection<string> roles, CancellationToken ct)
        => RecordAccess.EveryRow(await RecordRowAccess.BindAsync(services, type, roles, ct));

    /// <summary>Whether the bound reader sees every row already, so no grant is asked.</summary>
    private static bool Open(RecordModel type, IReadOnlyCollection<string> roles)
        => type is { RowAccess: null, RowGrant: null } || type.RowAccessDefaultAll
            || (type.RowAccess ?? []).Any(r => r.Where is null && r.From is null && RecordRowAccess.IsFor(type, r, roles));

    private static async Task<bool> CoverAsync(IServiceProvider services, RecordModel type, IEnumerable<string> names, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        var access = services.GetRequiredService<IDefinitionAccess>();
        HashSet<string>? granted = null;   // none held: not even a count, which reads no field
        foreach (var grant in type.Grants)
            if (grant.Permission is { } permission ? await access.CanOpenAsync(permission, roles, ct)
                : grant.Roles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)))
            {
                if (grant.Fields.Count == 0) return true;
                (granted ??= new(StringComparer.Ordinal) { "id" }).UnionWith(grant.Fields);
            }
        return granted is not null && names.All(granted.Contains);
    }

    /// <summary>The fields of the model a source reads; null when it has an input a grant does not open.</summary>
    public static IReadOnlyList<string>? SourceNames(RecordModel type, IReadOnlyDictionary<string, string?> parameters)
    {
        if (parameters.Any(p => !string.IsNullOrEmpty(p.Value) && !SourceInputs.Contains(p.Key))) return null;
        var names = new List<string>();
        foreach (var key in new[] { "fields", "search", "sort" }) names.AddRange(EntityJson.Names(parameters.Json(key)).Select(n => n.TrimStart('-')));
        foreach (var key in new[] { "value", "groupBy" })
            if (parameters.GetValueOrDefault(key) is { Length: > 0 } text) names.AddRange(RecordLookups.Names(text));
        // the label of a looked-up row asks the rights of that row
        if (parameters.GetValueOrDefault("label") is { Length: > 0 } label) names.AddRange(RecordOptionLabels.Own(label));
        // a choice list: without a label it shows the title, and it says which rows are active
        if (!parameters.ContainsKey("fields") && !parameters.ContainsKey("measures"))
        {
            if (!parameters.ContainsKey("label")) names.Add(type.TitleField ?? "id");
            if (parameters.GetValueOrDefault("activeOnly") is not "false") names.Add("is-active");
        }
        names.AddRange(OptionInputs.Order(parameters.GetValueOrDefault("order")).Select(o => o.Field));
        names.AddRange(WhereNames(parameters.Json("where")));
        names.AddRange((parameters.Json(RecordOrderBy.Parameter) as JsonArray ?? []).OfType<JsonObject>().SelectMany(o => RowNames(Str(o["expression"]))));
        foreach (var measure in (parameters.Json("measures") as JsonArray ?? []).OfType<JsonObject>())
            names.AddRange(WhereNames(measure["where"]).Concat(Str(measure["field"]) is { } field ? [field] : []));
        foreach (var part in new[] { "lookups", "counts" })
            names.AddRange((parameters.Json(part) as JsonArray ?? []).OfType<JsonObject>().Select(l => Str(l[part == "lookups" ? "field" : "on"]))
                .OfType<string>());
        return names;
    }

    /// <summary>The fields a count reads of the counted model.</summary>
    public static IEnumerable<string> CountNames(JsonObject count)
        => new[] { "parent", "field", "order" }.Select(k => Str(count[k])).OfType<string>().Concat(WhereNames(count["where"]))
            .Concat(RecordListTexts.Fields(Str(count["text"])));

    /// <summary>The fields a lookup reads of its target: its label (the title when left out) and its columns.</summary>
    public static IEnumerable<string> LookupNames(JsonObject lookup, RecordModel target)
    {
        var labels = lookup["label"] is JsonObject perLanguage ? perLanguage.Select(l => Str(l.Value)) : [Str(lookup["label"]) ?? target.TitleField ?? "id"];
        return labels.OfType<string>().SelectMany(RecordLookups.Names)
            .Concat((lookup["columns"] as JsonObject ?? []).Select(c => Str(c.Value)).OfType<string>());
    }

    private static IEnumerable<string> WhereNames(JsonNode? where) => where switch
    {
        JsonArray list => list.SelectMany(WhereNames),
        JsonObject entries => entries.Where(e => e.Value is not JsonObject byRows || !byRows.ContainsKey(RecordRowsIn.Key))
            .SelectMany(e => !e.Key.StartsWith('$') ? [e.Key]
            : Str(e.Value) is { } expression ? RowNames(expression) : WhereNames(e.Value)),
        _ => [],
    };

    /// <summary>The fields an expression reads of the row.</summary>
    private static IEnumerable<string> RowNames(string? expression)
        => RowField.Matches(expression ?? "").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
}
