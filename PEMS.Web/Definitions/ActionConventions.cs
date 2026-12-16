using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1236 (Robust Flexible DEC): the standard actions of a record type come from the record type and its form, not from a file. A key <c>{recordType}-{verb}</c>
/// (verb create, edit, update, toggle or delete; the record type published; the key used by a published form, as its <c>actionKey</c>, or by a form or page, as <c>/a/{key}</c>) needs no stored action.
/// A key no screen uses is not derived, so a record type never gains an action (a delete, say) that it did not offer:
/// <list type="bullet">
/// <item>handler: <c>record.create</c>, <c>record.update</c> (edit and update), <c>record.toggle</c> or <c>record.delete</c>, with <c>recordType</c>;</item>
/// <item><c>map</c> (create, edit, update): each field of the form(s) whose <c>actionKey</c> is this key (a merged form's mode included, <see cref="FormModes"/>) to the record field of the
/// same name, for the names the record type lets a write set (its fields that are not rollups, and isActive); so a posted name the form does not show is never written;</item>
/// <item><c>success</c>: create "{title} saved." / "{title} ثبت شد." with the record type's title; edit and update "Saved."; toggle "Status changed."; delete "Row deleted.";</item>
/// <item><c>redirect</c>: the record type's <c>listPage</c>, else <c>/p/{recordType}</c>.</item>
/// </list>
/// The required fields, unique rules, defaults and permissions are the record type's already (the record handlers read them). A stored action of <c>"kind": "convention"</c> holds only what
/// differs: its <c>parameters</c> are merged over the derived ones property by property, any other property replaces the derived one. A stored action of <c>"kind": "handler"</c> is used as it is.
/// The key stays what forms (<c>actionKey</c>), pages (<c>/a/{key}</c>) and the per-key grants name.
/// SCRUM-1260: a model has the same conventions under the key <c>{module}.{model}.{verb}</c> (<c>shop.order-line.create</c>): the model published, <c>map</c> over its slugs (not a rollup,
/// and <c>is-active</c>), <c>success</c> with the model's title, <c>redirect</c> to its list <c>/{module}/{model}</c>. The derived <c>m.x.save</c>, <c>m.x.delete</c> and <c>m.x.export</c> stay the
/// model defaults'.
/// </summary>
public sealed class ActionConventions(IDefinitionStore store, ActionConventions.UsageCache? usages = null)
{
    public const string Kind = "convention";

    private static readonly Regex KeyPattern = new("^(?<type>[a-z][a-z0-9]*(?:-[a-z0-9]+)*?)-(?<verb>create|edit|update|toggle|delete)$", RegexOptions.Compiled);

    /// <summary>SCRUM-1260: <c>{module}.{model}.{verb}</c>, slugs.</summary>
    private static readonly Regex ModelKeyPattern = new("^(?<type>[a-z][a-z0-9]*(?:-[a-z0-9]+)*\\.[a-z][a-z0-9]*(?:-[a-z0-9]+)*)\\.(?<verb>create|edit|update|toggle|delete)$", RegexOptions.Compiled);

    /// <summary>The record type (or the model address m.x, SCRUM-1260) and the verb a conventional key names; false for any other key.</summary>
    public static bool TryParse(string? key, out string recordType, out string verb)
    {
        var m = KeyPattern.Match(key ?? "");
        if (!m.Success) m = ModelKeyPattern.Match(key ?? "");
        recordType = m.Success ? m.Groups["type"].Value : "";
        verb = m.Success ? m.Groups["verb"].Value : "";
        return m.Success;
    }

    /// <summary>The record handler of a verb.</summary>
    public static string HandlerOf(string verb) => verb switch
    {
        "create" => "record.create",
        "edit" or "update" => "record.update",
        "toggle" => "record.toggle",
        _ => "record.delete",
    };

    /// <summary>
    /// True when a stored action says no more than the convention of its key would (the shipper retires such a System row once its file is no longer shipped): a record handler of the key's verb, on
    /// the key's record type, directly or as the only step of <c>action.steps</c>.
    /// </summary>
    public static bool IsRecordActionOfKey(string key, JsonObject root)
    {
        if (!TryParse(key, out var type, out var verb)) return false;
        var handler = EntityJson.Str(root["handler"]);
        var parameters = root["parameters"] as JsonObject;
        if (handler == "action.steps" && parameters?["steps"] is JsonArray { Count: 1 } steps && steps[0] is JsonObject step)
        {
            handler = EntityJson.Str(step["handler"]);
            parameters = step["parameters"] as JsonObject;
        }
        return handler == HandlerOf(verb) && EntityJson.Str(parameters?["recordType"]) == type;
    }

    /// <summary>
    /// The action to run for <paramref name="key"/>: the stored one when it is a full action, the derived one (with the stored override merged over it) when the key is conventional, else null.
    /// </summary>
    public async Task<JsonObject?> ResolveAsync(string key, JsonObject? stored, string appKey = "core", CancellationToken ct = default)
    {
        if (stored is not null && EntityJson.Str(stored["kind"]) != Kind) return stored;
        if (!TryParse(key, out var typeKey, out var verb)) return null;
        // only an action a screen uses exists by convention: a record type never gets a delete (or a toggle) that no form or page offers
        if (stored is null && !(await IndexAsync(appKey, ct)).Referenced.Contains(key)) return null;
        var isModel = RecordSql.IsModelKey(typeKey, out var module, out var model);   // SCRUM-1260
        var published = await store.GetPublishedAsync(isModel ? "model" : "record-type", typeKey, appKey, ct);
        if (published is null) return null;
        var type = isModel ? ModelRecords.Parse(module, model, published.PayloadJson) : RecordTypeKind.Parse(typeKey, published.PayloadJson);
        var isActive = RecordSql.SystemName(type, "isActive");

        var parameters = new JsonObject { ["recordType"] = typeKey };
        if (verb is "create" or "edit" or "update")
        {
            var map = new JsonObject();
            foreach (var name in await FormFieldsAsync(key, appKey, ct))
                if ((type.Field(name) is { Rollup: null } || name == isActive) && !map.ContainsKey(name)) map[name] = name;   // what a record write may set: a field (not a rollup) or isActive (is-active of a model)
            parameters["map"] = map;
        }
        var root = new JsonObject
        {
            ["kind"] = "handler",
            ["handler"] = HandlerOf(verb),
            ["parameters"] = parameters,
            ["success"] = Success(verb, published.TitleJson),
            ["redirect"] = isModel ? ModelRecords.Address(module, model) : type.ListPage ?? "/p/" + typeKey,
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

    /// <summary>The success text of a verb; create names the record type (its title, in both languages).</summary>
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
            if (title is JsonObject t) { en = EntityJson.Str(t["en"]); fa = EntityJson.Str(t["fa"]); }
            else if (title is JsonValue v && v.TryGetValue<string>(out var s)) en = fa = s;
        }
        catch (System.Text.Json.JsonException) { }
        return string.IsNullOrWhiteSpace(en) || string.IsNullOrWhiteSpace(fa) ? Std("success.saved") : Std("success.created", TranslatableText.Of(("en", en), ("fa", fa)));
    }

    /// <summary>SCRUM-1279: an engine text of default-texts.json (fa and en) as the JSON map of the action result.</summary>
    private static JsonObject Std(string key, params object?[] args) => DefaultTexts.Json(DefaultTexts.Format(key, args));

    // ------------------------------------------------------------------ the forms and pages that use an action

    internal sealed record UsageIndex(string Signature, IReadOnlyDictionary<string, IReadOnlyList<string>> Fields, IReadOnlySet<string> Referenced);

    /// <summary>SCRUM-767: the last usage index. The process shares one (<see cref="Shared"/>); the impact check, which reads drafts over the published definitions, has its own, so it does not make the runtime build its index again.</summary>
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

    /// <summary>The action keys a published form names (<c>actionKey</c>, a mode's included) or a published form or page posts to (<c>/a/{key}</c>).</summary>
    public async Task<bool> IsUsedAsync(string actionKey, string appKey = "core", CancellationToken ct = default)
        => (await IndexAsync(appKey, ct)).Referenced.Contains(actionKey);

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
            var effective = FormModes.HasModes(payload) ? FormModes.Offered(payload).Select(m => FormModes.Apply(payload, m)).ToArray() : new[] { payload };   // SCRUM-1270: the modes the form offers
            foreach (var f in effective.OfType<JsonObject>())
            {
                if (EntityJson.Str(f["actionKey"]) is not { } action) continue;
                if (!byAction.TryGetValue(action, out var names)) byAction[action] = names = [];
                foreach (var field in (f["fields"] as JsonArray ?? []).OfType<JsonObject>())
                    if (EntityJson.Str(field["name"]) is { } name && !names.Contains(name)) names.Add(name);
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
