using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The hydrate stage for forms: a field with <c>optionsFrom</c> gets its options from the data source definition of that key, read with the rights of the user. A source the user may not read, or that
/// does not exist, gives no options and a problem the host logs; the form is never filled with data the user may not see.
/// </summary>
public sealed class FormOptionsHydrator(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IDataSourceProvider> providers, HydrationCache? cache = null) : IDefinitionHydrator
{
    public const string OptionsKey = "options";
    public const string ProblemsKey = "problems";
    private readonly Dictionary<string, IDataSourceProvider> _providers = providers.ToDictionary(p => p.Key, StringComparer.Ordinal);

    public int Order => 100;

    public async Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default)
    {
        if (definition.Source.Kind != "form" || definition.Payload["fields"] is not JsonArray fields) return;
        var options = new Dictionary<string, IReadOnlyList<FieldOption>>(StringComparer.Ordinal);
        var problems = new List<string>();
        var oneField = request.Parameters?.ContainsKey(OptionSearch.OneField) == true;   // SCRUM-1384: a searched field starts empty (SearchAsync, ChosenAsync), and so does every field while one is asked
        foreach (var field in fields.OfType<JsonObject>())
        {
            var name = DataSourceDefinitionKind.Str(field["name"]);
            var from = DataSourceDefinitionKind.Str(field["optionsFrom"]);
            // SCRUM-1250 (model basis, E3): optionsSource is the same source written in the field, named after the form and the field
            var inline = field["optionsSource"] as JsonObject;
            if (name is null || (from is null && inline is null)) continue;
            options[name] = oneField || field["searched"] is JsonValue v && v.TryGetValue<bool>(out var searched) && searched ? []
                : await LoadAsync(from ?? InlineKey(definition.Source.Key, name), request, QueryOf(field["optionsArgs"].Deserialize<Dictionary<string, string>>(), request), problems, ct, inline);
        }
        definition.Hydrated[OptionsKey] = options;
        definition.Hydrated[ProblemsKey] = problems;
        definition.Counts["optionLists"] = options.Count;
        definition.Counts["options"] = options.Values.Sum(o => o.Count);
        if (cache is not null) { definition.Counts["cacheHits"] = (int)cache.Hits; definition.Counts["cacheMisses"] = (int)cache.Misses; }   // running totals, SCRUM-574
    }

    /// <summary>SCRUM-1384: the options of a searched field the search finds, from its own source and with the rights of the user.</summary>
    public Task<IReadOnlyList<FieldOption>> SearchAsync(string form, FieldDescriptor field, PipelineRequest request, OptionSearch search, CancellationToken ct)
        => LoadAsync(field.OptionsFrom ?? InlineKey(form, field.Name), request, QueryOf(field.OptionsArgs, request), [], ct, field.OptionsSource, search);

    /// <summary>SCRUM-1384: the options of a form with, for each searched field, the options of its chosen values: they label the field and are the ones a post may name.</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<FieldOption>>> ChosenAsync(string form, IEnumerable<FieldDescriptor> searched, PipelineRequest request,
        IReadOnlyDictionary<string, IReadOnlyList<FieldOption>> options, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var all = new Dictionary<string, IReadOnlyList<FieldOption>>(options, StringComparer.Ordinal);
        foreach (var field in searched)
        {
            var value = values.GetValueOrDefault(field.Name) ?? "";
            string[] chosen = field.Kind == FieldKind.MultiSelect ? value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : value.Length > 0 ? [value] : [];
            all[field.Name] = chosen.Length == 0 ? [] : await SearchAsync(form, field, request, new OptionSearch(null, 1, chosen), ct);
        }
        return all;
    }

    /// <summary>The key an inline source of options is logged and cached under: the form and the field.</summary>
    public static string InlineKey(string form, string field) => "inline:" + form + ":" + field;

    /// <summary>SCRUM-820: the values the field's optionsArgs name, taken from the request (the query of the form address); nothing else of the request reaches the source.</summary>
    private static Dictionary<string, string?> QueryOf(IReadOnlyDictionary<string, string>? map, PipelineRequest request)
    {
        var query = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (argument, from) in map ?? new Dictionary<string, string>())
            if (request.Parameters is not null && request.Parameters.TryGetValue(from, out var value) && !string.IsNullOrWhiteSpace(value)) query[argument] = value;
        return query;
    }

    /// <summary>
    /// SCRUM-1283: the hydrator's own decision about a data source of options, before anything is read (<see cref="LoadAsync"/> follows it): missing, not readable for the user (its permission
    /// with its grants), not a list of options, no registered provider, or a provider whose roles the user lacks; else the source and its provider (null for a static list).
    /// </summary>
    private async Task<(OptionsAccess Access, PublishedDefinition? Published, JsonObject? Root, IDataSourceProvider? Provider)> DecideAsync(string key, PipelineRequest request, CancellationToken ct, JsonObject? inline = null)
    {
        // an inline source (a field's optionsSource) is the payload itself; its cache key holds the hash of that payload
        var published = inline is null ? await store.GetPublishedAsync("data-source", key, request.AppKey, ct)
            : new PublishedDefinition("data-source", key, request.AppKey, 1, inline.ToJsonString(), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(inline.ToJsonString()))));
        if (published is null) return (OptionsAccess.Missing, null, null, null);
        var root = (JsonObject)JsonNode.Parse(published.PayloadJson)!;
        if (!await access.CanOpenAsync("data-source", key, DataSourceDefinitionKind.Str(root["permission"]), request.Roles, ct) || !DefinitionRoles.Allow(root, request.Roles)) return (OptionsAccess.Forbidden, published, root, null);
        if (DataSourceDefinitionKind.Str(root["kind"]) == "grid") return (OptionsAccess.NotOptions, published, root, null);
        if (DataSourceDefinitionKind.Str(root["kind"]) == "static") return (OptionsAccess.Allowed, published, root, null);
        var providerKey = DataSourceDefinitionKind.Str(root["provider"]);
        if (providerKey is null || !_providers.TryGetValue(providerKey, out var provider)) return (OptionsAccess.NoProvider, published, root, null);
        if (provider.AllowedRoles is not null && !provider.AllowedRoles.Any(r => request.Roles.Contains(r, StringComparer.OrdinalIgnoreCase))) return (OptionsAccess.ProviderForbidden, published, root, provider);
        return (OptionsAccess.Allowed, published, root, provider);
    }

    private static Dictionary<string, string?> ParametersOf(JsonObject root)
        => (root["parameters"] as JsonObject)?.ToDictionary(p => p.Key, p => (string?)DataSourceDefinitionKind.Str(p.Value) ?? p.Value?.ToJsonString(), StringComparer.Ordinal) ?? new Dictionary<string, string?>();

    /// <summary>
    /// SCRUM-1283: whether the user of <paramref name="request"/> may read the options of the data source <paramref name="key"/>, as <see cref="HydrateAsync"/> decides it: the hydrator's own
    /// decision (<see cref="DecideAsync"/>), then the provider's gate (<see cref="IAccessGate{TRequest}"/>, the check its load makes first: <see cref="OptionsAccess.Denied"/>).
    /// </summary>
    public async Task<OptionsAccess> AccessAsync(string key, PipelineRequest request, CancellationToken ct = default)
    {
        var (decided, _, root, provider) = await DecideAsync(key, request, ct);
        if (decided != OptionsAccess.Allowed || provider is not IAccessGate<DataSourceRequest> gate) return decided;
        return await gate.MayAsync(new DataSourceRequest(request.Culture, request.Roles, request.UserName, ParametersOf(root!), new Dictionary<string, string?>(StringComparer.Ordinal)), ct)
            ? OptionsAccess.Allowed : OptionsAccess.Denied;
    }

    /// <summary>SCRUM-767: the options of one data source for a part that is no form field (the filters of a page), decided and read as <see cref="HydrateAsync"/> does it; with <paramref name="search"/> only the ones it asks for (SCRUM-1384).</summary>
    public async Task<(OptionsAccess Access, IReadOnlyList<FieldOption> Options)> OptionsAsync(string key, PipelineRequest request, CancellationToken ct = default, OptionSearch? search = null)
    {
        var decided = await AccessAsync(key, request, ct);
        return decided == OptionsAccess.Allowed ? (decided, await LoadAsync(key, request, new(StringComparer.Ordinal), [], ct, search: search)) : (decided, []);
    }

    private async Task<IReadOnlyList<FieldOption>> LoadAsync(string key, PipelineRequest request, Dictionary<string, string?> query, List<string> problems, CancellationToken ct, JsonObject? inline = null, OptionSearch? search = null)
    {
        var (decided, published, root, provider) = await DecideAsync(key, request, ct, inline);
        switch (decided)
        {
            case OptionsAccess.Missing: problems.Add($"The data source \"{key}\" does not exist."); return [];
            case OptionsAccess.Forbidden: problems.Add($"The user may not read the data source \"{key}\"."); return [];
            case OptionsAccess.NotOptions: problems.Add($"The data source \"{key}\" gives grid rows, not options."); return [];
            case OptionsAccess.NoProvider: problems.Add($"The provider of \"{key}\" is not registered."); return [];
            case OptionsAccess.ProviderForbidden: problems.Add($"The user may not read the provider \"{DataSourceDefinitionKind.Str(root!["provider"])}\"."); return [];
        }
        IReadOnlyList<FieldOption> Found(IReadOnlyList<FieldOption> all) => search?.Of(all) ?? all;
        if (provider is null)
            return Found((root!["items"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(o => new FieldOption { Value = DataSourceDefinitionKind.Str(o["value"])!, Label = o["label"]!.Deserialize<TranslatableText>(PemsJson.Options)! }).ToList());

        var parameters = ParametersOf(root!);
        var dataRequest = new DataSourceRequest(request.Culture, request.Roles, request.UserName, parameters, query);
        if (search is not null && provider.Searches(parameters)) return (await provider.LoadAsync(dataRequest with { Search = search }, ct)).Skip(search.Skip).ToList();
        if (cache is null || provider.CacheSeconds <= 0) return Found(await provider.LoadAsync(dataRequest, ct));
        // SCRUM-574: shared by the users of one permission set; the key holds the definition hash, the sorted roles, the culture and the parameters
        var cacheKey = HydrationCache.Key(published!.ContentHash, request.Roles, request.Culture, "options:" + key + ":" + string.Join(';', parameters.Concat(query).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value)));
        return Found(await cache.GetOrAddAsync(cacheKey, TimeSpan.FromSeconds(provider.CacheSeconds), () => provider.LoadAsync(dataRequest, ct)));
    }
}
