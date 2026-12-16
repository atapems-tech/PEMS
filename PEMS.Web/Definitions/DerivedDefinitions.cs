using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-767: answers whether a key is derived at run time, with the engines that derive it (<see cref="DerivedModelStore"/> for the pages, forms, data sources and actions of a model,
/// <see cref="ActionConventions"/> for the conventional actions), over the published definitions with the drafts on top. It reads the definition store itself and not the module switch: a definition
/// of a module that is switched off is there, only not served. It keeps its own indexes, so a check never throws away the ones the runtime shares. Scoped, as the store is.
/// A related help article is named by its code, not by the key of the definition that holds it (<see cref="HelpArticleKind"/>), so a code is there when a published help definition has that article.
/// </summary>
public sealed class DerivedDefinitions(DefinitionStore store) : IDerivedDefinitions
{
    private readonly DerivedModelStore.OfferCache _offers = new();
    private readonly ActionConventions.UsageCache _usages = new();
    private readonly Dictionary<string, IReadOnlySet<string>> _codes = new(StringComparer.Ordinal);

    public async Task<bool> ExistsAsync(string kind, string key, DraftedDefinitions drafts, CancellationToken ct = default)
    {
        var drafted = new DraftedDefinitionStore(store, drafts);
        if (kind == HelpArticleApplier.ListKey) return (await drafted.ListPublishedAsync(kind, "core", ct)).Any(d => CodesOf(d).Contains(key));
        if (kind is not ("page" or "form" or "data-source" or "action")) return false;   // the kinds the two engines derive
        var definitions = new DerivedModelStore(new DerivedDataSourceStore(drafted), offers: _offers);
        try
        {
            if (await definitions.GetPublishedAsync(kind, key, "core", ct) is not null) return true;
            return kind == "action" && await new ActionConventions(definitions, _usages).ResolveAsync(key, null, "core", ct) is not null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or InvalidCastException or KeyNotFoundException)
        {
            return false;   // a screen or model the engines cannot read derives nothing: the reference is missing, and the screen's own check says why
        }
    }

    /// <summary>The codes of the articles a help definition holds (one article or a bundle), kept by its content while the check runs.</summary>
    private IReadOnlySet<string> CodesOf(PublishedDefinition help)
    {
        var at = help.Key + "|" + help.ContentHash;
        if (_codes.TryGetValue(at, out var codes)) return codes;
        try { codes = JsonNode.Parse(help.PayloadJson) is JsonObject root ? HelpArticleKind.Articles(root).Select(a => EntityJson.Str(a["code"])).OfType<string>().ToHashSet(StringComparer.Ordinal) : new HashSet<string>(); }
        catch (JsonException) { codes = new HashSet<string>(); }
        return _codes[at] = codes;
    }
}
