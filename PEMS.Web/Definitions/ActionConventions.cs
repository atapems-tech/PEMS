using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The standard actions of a model come from the model and its form, not from a file. A key no screen uses is not derived, so a model never gains an
/// action (a delete, say) that it did not offer.</summary>
public sealed class ActionConventions(IDefinitionStore store, ActionConventions.UsageCache? usages = null)
{
    public const string Kind = "convention";

    private static readonly Regex KeyPattern = new("^(?<type>[a-z][a-z0-9]*(?:-[a-z0-9]+)*?)-(?<verb>create|edit|update|toggle|delete)$",
        RegexOptions.Compiled);

    private static readonly Regex ModelKeyPattern =
        new("^(?<type>[a-z][a-z0-9]*(?:-[a-z0-9]+)*\\.[a-z][a-z0-9]*(?:-[a-z0-9]+)*)\\.(?<verb>create|edit|update|toggle|delete)$", RegexOptions.Compiled);

    /// <summary>The model address m.x and the verb a conventional key names; false for any other key.</summary>
    public static bool TryParse(string? key, out string recordType, out string verb)
    {
        var m = KeyPattern.Match(key ?? "");
        if (!m.Success) m = ModelKeyPattern.Match(key ?? "");
        recordType = m.Success ? m.Groups["type"].Value : "";
        verb = m.Success ? m.Groups["verb"].Value : "";
        return m.Success;
    }

    public static string HandlerOf(string verb) => verb switch
    {
        "create" => "record.create",
        "edit" or "update" => "record.update",
        "toggle" => "record.toggle",
        _ => "record.delete",
    };

    /// <summary>True when a stored action says no more than the convention of its key would (the shipper retires such a System row once its file is no longer
    /// shipped).</summary>
    public static bool IsRecordActionOfKey(string key, JsonObject root)
    {
        if (!TryParse(key, out var type, out var verb)) return false;
        var handler = Str(root["handler"]);
        var parameters = root["parameters"] as JsonObject;
        if (handler == "action.steps" && parameters?["steps"] is JsonArray { Count: 1 } steps && steps[0] is JsonObject step)
        {
            handler = Str(step["handler"]);
            parameters = step["parameters"] as JsonObject;
        }
        return handler == HandlerOf(verb) && Str(parameters?["recordType"]) == type;
    }

    /// <summary>The action to run for <paramref name="key"/>: the stored one when it is a full action, the derived one (with the stored override merged over
    /// it) when the key is conventional, else null.</summary>
    public async Task<JsonObject?> ResolveAsync(string key, JsonObject? stored, string appKey = "core", CancellationToken ct = default)
    {
        if (stored is not null && Str(stored["kind"]) != Kind) return stored;
        if (!TryParse(key, out var typeKey, out var verb)) return null;
        // only an action a screen uses exists by convention: a model never gets a delete (or a toggle) that no form or page offers
        if (stored is null && !(await IndexAsync(appKey, ct)).Referenced.Contains(key)) return null;
        var published = await store.GetPublishedAsync(SlugKinds.Model, typeKey, appKey, ct)
            ?? await ConvertedKeys.ModelOfRecordTypeAsync(store, typeKey, ct);
        if (published is null || !RecordSql.IsModelKey(published.Key, out var module, out var model)) return null;
        var type = ModelRecords.Parse(module, model, published.PayloadJson);

        var parameters = new JsonObject { ["recordType"] = published.Key };
        if (verb is "create" or "edit" or "update")
        {
            var map = new JsonObject();
            foreach (var name in await FormFieldsAsync(key, appKey, ct))
                // what a record write may set: a field (not a rollup) or is-active
                if ((type.Field(name) is { Rollup: null } || name == "is-active") && !map.ContainsKey(name)) map[name] = name;
            parameters["map"] = map;
        }
        var root = new JsonObject
        {
            ["kind"] = "handler",
            ["handler"] = HandlerOf(verb),
            ["parameters"] = parameters,
            ["success"] = Success(verb, published.TitleJson),
            ["redirect"] = type.ListPage ?? ModelRecords.Address(module, model),
        };
        if (stored is null) return root;
        foreach (var (name, value) in stored)
        {
            if (name == "kind") continue;
            if (name == "parameters" && value is JsonObject overrides)
            {
                foreach (var (p, v) in overrides) parameters[p] = v?.DeepClone();
                continue;
            }
            root[name] = value?.DeepClone();
        }
        return root;
    }

    /// <summary>The success text of a verb; create names the model (its title, in both languages).</summary>
    public static JsonObject Success(string verb, string? recordTypeTitleJson)
    {
        if (verb != "create") return verb switch
        {
            "toggle" => Std("success.toggle"),
            "delete" => Std("success.delete"),
            _ => Std("success.saved"),
        };
        string? en = null, fa = null;
        try
        {
            var title = recordTypeTitleJson is null ? null : JsonNode.Parse(recordTypeTitleJson);
            if (title is JsonObject t) { en = Str(t["en"]); fa = Str(t["fa"]); }
            else if (Str(title) is { } s) en = fa = s;
        }
        catch (System.Text.Json.JsonException) { }
        return string.IsNullOrWhiteSpace(en) || string.IsNullOrWhiteSpace(fa) ? Std("success.saved") : Std("success.created", Msg(en, fa));
    }

    private static JsonObject Std(string key, params object?[] args) => DefaultTexts.Json(DefaultTexts.Format(key, args));

    // ------------------------------------------------------------------ the forms and pages that use an action

    internal sealed record UsageIndex(string Signature, IReadOnlyDictionary<string, IReadOnlyList<string>> Fields, IReadOnlySet<string> Referenced);

    /// <summary>The last usage index. The process shares one (<see cref="Shared"/>); the impact check, which reads drafts over the published definitions, has
    /// its own, so it does not make the runtime build its index again.</summary>
    public sealed class UsageCache
    {
        internal static readonly UsageCache Shared = new();
        internal volatile UsageIndex Index = new("", new Dictionary<string, IReadOnlyList<string>>(), new HashSet<string>());
    }

    private readonly UsageCache _usages = usages ?? UsageCache.Shared;
    private static readonly Regex ActionAddress = new(@"/a/(?<key>[a-z0-9][a-z0-9._-]*)", RegexOptions.Compiled);

    /// <summary>The field names, in form order, of every form (and form mode) whose <c>actionKey</c> is <paramref name="actionKey"/>.</summary>
    public async Task<IReadOnlyList<string>> FormFieldsAsync(string actionKey, string appKey = "core", CancellationToken ct = default)
        => (await IndexAsync(appKey, ct)).Fields.TryGetValue(actionKey, out var names) ? names : [];

    private async Task<UsageIndex> IndexAsync(string appKey, CancellationToken ct)
    {
        var forms = await store.ListPublishedAsync("form", appKey, ct);
        var pages = await store.ListPublishedAsync("page", appKey, ct);
        var signature = Signature(appKey, forms, pages);
        var index = _usages.Index;
        if (index.Signature == signature) return index;
        var fields = Build(forms);
        var referenced = new HashSet<string>(fields.Keys, StringComparer.Ordinal);
        foreach (var d in forms.Concat(pages))
            foreach (Match m in ActionAddress.Matches(d.PayloadJson)) referenced.Add(m.Groups["key"].Value);
        index = new UsageIndex(signature, fields, referenced);
        _usages.Index = index;
        return index;
    }

    private static Dictionary<string, IReadOnlyList<string>> Build(IReadOnlyList<PublishedDefinition> forms)
    {
        var byAction = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var form in forms)
        {
            JsonNode? payload;
            try { payload = JsonNode.Parse(form.PayloadJson); } catch (System.Text.Json.JsonException) { continue; }
            if (payload is not JsonObject) continue;
            // the modes the form offers
            var effective = FormModes.HasModes(payload) ? FormModes.Offered(payload).Select(m => FormModes.Apply(payload, m)).ToArray() : new[] { payload };
            foreach (var f in effective.OfType<JsonObject>())
            {
                if (Str(f["actionKey"]) is not { } action) continue;
                if (!byAction.TryGetValue(action, out var names)) byAction[action] = names = [];
                foreach (var field in Objects(f["fields"]))
                    if (Str(field["name"]) is { } name && !names.Contains(name)) names.Add(name);
            }
        }
        return byAction.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.Ordinal);
    }

    private static string Signature(string appKey, IReadOnlyList<PublishedDefinition> forms, IReadOnlyList<PublishedDefinition> pages)
    {
        var sb = new StringBuilder(appKey).Append('|');
        foreach (var d in forms.OrderBy(d => d.Key, StringComparer.Ordinal)) sb.Append(d.Key).Append(':').Append(d.ContentHash).Append(';');
        sb.Append('|');
        foreach (var d in pages.OrderBy(d => d.Key, StringComparer.Ordinal)) sb.Append(d.Key).Append(':').Append(d.ContentHash).Append(';');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
