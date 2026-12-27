using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>
/// SCRUM-1259 (W2-B of SCRUM-1250): the designers of the redesign kinds; see <see cref="IKindDesigner"/>. Edits go to the open draft through the definition
/// service (opened when there is none); nothing is published here. The slug rule is <see cref="Slug"/>; the kind validators check the whole draft again
/// when it is validated and published.
/// </summary>
public sealed partial class KindDesigner(IDefinitionService definitions, IDefinitionStore? store = null) : IKindDesigner
{
    /// <summary>The model field types (<c>ModelDefinitionKind.Types</c>, the same list).</summary>
    public static readonly IReadOnlyList<string> FieldTypes = ["text", "number", "decimal", "date", "datetime", "bool", "user", "file",
        "choice", "status", "lookup"];

    private const int MaxFormula = 2000;
    private const int MaxRoles = 50;

    // ------------------------------------------------------------------ reading

    public async Task<List<SlugItemRow>> SlugItemsAsync(string reference, string list, string? item = null)
    {
        var (found, current, published) = await ReadAsync(reference);
        if (found is null || current is null) return [];
        var (pointer, items, _) = ListOf(current, list, item);
        if (items is null) return [];
        var (_, publishedItems, _) = published is null ? default : ListOf(published, list, item);
        var publishedSlugs = Slug.SlugsIn(publishedItems).ToHashSet(StringComparer.Ordinal);
        var rows = new List<SlugItemRow>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not JsonObject o) continue;
            var effect = (list ?? "").Trim() == "effects";
            var slug = (effect ? Str(o["kind"]) : Str(o["slug"])) ?? "";
            var (en, fa) = Texts(effect ? o["text"] : o["title"]);
            rows.Add(new SlugItemRow(reference + "|" + pointer + "|" + i.ToString(CultureInfo.InvariantCulture), i, slug, en, fa, Str(o["type"]) ?? "",
                Size(o), Bool(o["required"]),
                Show(o["default"]), Str(o["target"]) ?? "", Str(o["formula"]) ?? "", Join(o["read"]), Join(o["write"]), (o["choices"] as JsonArray)?.Count ?? 0,
                Bool(o["retired"]), !effect && slug.Length > 0 && publishedSlugs.Contains(slug), effect ? Describe(o) : Str(o["help"]?["en"]) ?? "",
                Join(o["from"]), Str(o["to"]) ?? "", Join(o["roles"]), Str(o["condition"]) ?? "", (o["effects"] as JsonArray)?.Count
                    ?? 0, Bool(o["initial"]), Bool(o["final"])));
        }
        return rows;
    }

    public async Task<List<SlugItemValues>> SlugItemAsync(string reference, string list, string? slug = null, string? item = null, string? culture = null)
    {
        var (found, current, publishedRoot) = await ReadAsync(reference);
        if (found is null || current is null) return [];
        Slug.TryParseKey(found.Kind, found.Key, out var module, out var model, out var own);
        var modelSlug = found.Kind == SlugKinds.Model ? own : model ?? "";
        var (_, items, _) = ListOf(current, list, item);
        var (_, publishedItems, _) = publishedRoot is null ? default : ListOf(publishedRoot, list, item);
        var self = (slug ?? "").Trim();
        var siblings = Slug.SlugsIn(items).Where(s => s != self).ToList();
        var o = self.Length == 0 ? null : (items ?? []).OfType<JsonObject>().FirstOrDefault(x => Str(x["slug"]) == self);
        var (en, fa) = Texts(o?["title"]);
        var (helpEn, helpFa) = Texts(o?["help"]);
        var condition = Str(o?["condition"]);
        var rows = ConditionRows.Read(condition);
        var reason = o is null || (list ?? "").Trim() != "fields" ? null : await FixedReasonAsync(reference, $"/fields/{items!.IndexOf(o)}/type", culture);
        var (choicesModule, choicesModel, choicesField) = NamedChoices(o);
        return
        [
            new SlugItemValues(reference, module ?? "", modelSlug, (item ?? "").Trim(), o is null ? "" : self, o is null ? "" : self, en, fa,
                string.Join(",", siblings),
                Str(o?["type"]) ?? "", Show(o?["maxLength"]), Show(o?["precision"]), Show(o?["scale"]), Bool(o?["required"]) ? "true"
                    : "", Show(o?["default"]), Str(o?["target"]) ?? "",
                Str(o?["formula"]) ?? "", Join(o?["read"]), Join(o?["write"]), helpEn, helpFa,
                o?["from"] is JsonArray from ? string.Join(",", from.Select(Str).OfType<string>()) : "", Str(o?["to"])
                    ?? "", Join(o?["roles"]), Str(o?["condition"]) ?? "",
                Bool(o?["initial"]) ? "true" : "", Bool(o?["final"]) ? "true" : "",
                // SCRUM-1265: the edit form freezes the slug only then
                Published: o is not null && Slug.SlugsIn(publishedItems).Contains(self, StringComparer.Ordinal) ? "true" : "",
                Tone: Str(o?["tone"]) ?? "auto", Choices: ChoiceLines(o?["choices"]), ConditionText: rows is null ? condition ?? ""
                    : "", ConditionMatch: rows?.Any == true ? "any" : "all",
                ConditionRows: ConditionRows.ToLines(rows?.Rows ?? []), Effects: o?["effects"] is JsonArray effects
                    ? await EffectLinesAsync(reference, effects, culture) : "", Chosen: o?["choices"] is null ? "" : "true",
                Value: list == "choices" ? Str(o?["value"]) ?? "" : "", Number: list == "choices" && IsNumber(FieldOf(current, Clean(item))) ? "true" : "",
                FixedType: reason is null ? "" : Str(o?["type"]) ?? "", FixedReason: reason ?? "", ChoicesOf: Str(o?["choices"])
                    ?? "", ChoicesModule: choicesModule,
                ChoicesModel: choicesModel, ChoicesField: choicesField)
        ];
    }

    /// <summary>SCRUM-1419: what a step does, a sentence a line, with the names of the model's fields.</summary>
    private async Task<string> EffectLinesAsync(string reference, JsonArray effects, string? culture)
    {
        var (_, model, _) = await ReadAsync(ModelOf(reference));
        var words = new EffectWords(model, culture);
        return string.Join("\n", effects.OfType<JsonObject>().Select(words.Of));
    }

    public async Task<List<SlugOption>> SlugOptionsAsync(string reference, string list, string? culture = null)
    {
        // the fields a workflow names are its model's, the statuses a model names its workflow's
        reference = (list ?? "").Trim() == "fields" ? ModelOf(reference) : WorkflowOf(reference);
        var (_, current, _) = await ReadAsync(reference);
        var (_, items, _) = current is null ? default : ListOf(current, list, null);
        return (items ?? []).OfType<JsonObject>().Where(o => Slug.IsValid(Str(o["slug"])))
            .Select(o => new SlugOption(Str(o["slug"])!, Label(Str(o["slug"])!, o["title"], culture))).ToList();
    }

    public async Task<List<SlugOption>> ModelOptionsAsync(string? culture = null)
    {
        var page = await definitions.ListAsync(new DefinitionListQuery(SlugKinds.Model, "core", null, null, [], 1, 2000));
        var options = page.Items.Where(d => Slug.TryParseKey(SlugKinds.Model, d.Key, out _, out _, out _)).OrderBy(d => d.Key, StringComparer.Ordinal)
            .Select(d => new SlugOption(d.Key, Label(d.Key, ParseOrNull(d.TitleJson), culture))).ToList();
        if (store is null) return options;
        // SCRUM-1420: the platform tables the shipped lookups point to, so a field that points to one shows its name and keeps it
        var models = await store.ListPublishedAsync(SlugKinds.Model);
        var table = (culture ?? "").StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? "جدول سامانه" : "platform table";
        options.AddRange(ModelTargets.PlatformTargets(models).Select(t => new SlugOption(t, Label(table, ModelTargets.Title(t, models), culture))));
        return options;
    }

    // ------------------------------------------------------------------ shared parts

    /// <summary>The roots a transition condition reads (the same as the workflow kind's).</summary>
    private static readonly string[] ConditionRoots = ["record", "user"];

    private static Task<(bool Success, string? Error)> Refuse(string error) => Task.FromResult((false, (string?)error));

    private static bool IsKind(string reference, string kind) => (reference ?? "").Split(':', 3) is [_, var k, _] && k == kind;

    /// <summary>The model of a workflow reference (a workflow has its model's key); any other reference as it is.</summary>
    public static string ModelOf(string reference)
        => (reference ?? "").Split(':', 3) is [var app, SlugKinds.Workflow or DefinitionSections.Flow, var key]
            ? $"{app}:{SlugKinds.Model}:{key}" : reference ?? "";

    /// <summary>SCRUM-1268: the reference of the workflow of the model at <paramref name="reference"/> (its own for a workflow), so a part of the model
    /// names its statuses.</summary>
    internal static string WorkflowOf(string reference)
        => (reference ?? "").Split(':', 3) is [var app, SlugKinds.Model, var key]
            ? $"{app}:{SlugKinds.Workflow}:{key.Replace(ServedDefinitions.StoredMark, "", StringComparison.Ordinal)}" : reference ?? "";

    /// <summary>
    /// Adds (<paramref name="self"/> empty) or renames an item of a slug list: the slug is made from the English name when it is not given, it must be free
    /// among the siblings (and not reserved for its kind), and an existing item keeps its slug. <paramref name="more"/> sets the item's own properties (an
    /// error stops the edit). SCRUM-1265: with <paramref name="published"/> (the slugs of the published version), an existing item that is not published
    /// takes <paramref name="slug"/> (see <see cref="Rename"/>).
    /// </summary>
    internal static string? SaveNamed(JsonArray items, string kind, string siblings, string? self, string? slug, string titleEn, string titleFa,
        Func<JsonObject, string?> more,
        IReadOnlyCollection<string>? published = null)
    {
        var own = Clean(self);
        JsonObject target;
        if (own is null)
        {
            var s = Clean(slug) ?? Slug.FromName(titleEn);
            var check = Slug.Check(kind, s, Slug.SlugsIn(items).ToList());
            if (!check.Available) return Refusal(kind, check, siblings);
            target = new JsonObject { ["slug"] = s };
            items.Add(target);
        }
        else
        {
            target = items.OfType<JsonObject>().FirstOrDefault(o => Str(o["slug"]) == own)!;
            if (target is null) return $"There is no {kind} '{own}'.";
            if (published is not null && Rename(items, target, kind, siblings, slug, published).Problem is { } refused) return refused;
        }
        target["title"] = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
        return more(target);
    }

    /// <summary>
    /// SCRUM-1265 (design §3.4d rule 4): an item that is not published yet takes <paramref name="slug"/>, which followed its English name in the edit form,
    /// when it is free among the siblings; a published item keeps its slug (the schema, addresses and permissions hang on it), so only its title changes.
    /// Answers the old slug when the item was renamed, or the refusal.
    /// </summary>
    internal static (string? Old, string? Problem) Rename(JsonArray items, JsonObject target, string kind, string siblings, string? slug,
        IReadOnlyCollection<string> published)
    {
        var own = Str(target["slug"]);
        var wanted = Clean(slug);
        if (own is null || wanted is null || wanted == own || published.Contains(own)) return (null, null);
        var check = Slug.Check(kind, wanted, Slug.SlugsIn(items).Where(x => x != own).ToList());
        if (!check.Available) return (null, Refusal(kind, check, siblings));
        target["slug"] = wanted;
        return (own, null);
    }

    /// <summary>SCRUM-1265: a field of a model was renamed before it was published: the model's title field and its indexes follow.</summary>
    internal static void FollowFieldRename(JsonObject model, string old, string now)
    {
        if (Str(model["titleField"]) == old) model["titleField"] = now;
        foreach (var index in (model["indexes"] as JsonArray ?? []).OfType<JsonObject>())
            if (index["fields"] is JsonArray fields)
                for (var i = 0; i < fields.Count; i++)
                    if (Str(fields[i]) == old) fields[i] = now;
    }

    internal static string Refusal(string kind, SlugCheck check, string siblings) => check.Problem switch
    {
        SlugProblem.Empty => $"The {kind} needs an English name that gives a slug (Latin letters or digits).",
        SlugProblem.Format => $"'{check.Slug}' is not a slug: lowercase letters, digits and single dashes, a letter first, "
            + $"at most {Slug.MaxLength} characters.",
        SlugProblem.Reserved => $"'{check.Slug}' is reserved for a {kind}" + (check.Suggestion is { } r ? $"; '{r}' is free." : "."),
        SlugProblem.Taken => $"'{check.Slug}' is already used among {siblings}" + (check.Suggestion is { } t ? $"; '{t}' is free." : "."),
        _ => $"The slug '{check.Slug}' cannot be used.",
    };

    /// <summary>The list a <c>list</c> name points to in a payload, its pointer, and an error: fields and choices (of the field <paramref name="item"/>) of
    /// a model; statuses, transitions and effects (of the transition <paramref name="item"/>) of a workflow.</summary>
    public static (string Pointer, JsonArray? Items, string? Error) ListOf(JsonObject root, string? list, string? item)
    {
        var name = (list ?? "").Trim();
        var owner = (item ?? "").Trim();
        switch (name)
        {
            case "fields":
                return ("/fields", root["fields"] as JsonArray, null);
            case "choices":
                var fields = root["fields"] as JsonArray ?? [];
                for (var i = 0; i < fields.Count; i++)
                    if (fields[i] is JsonObject f && Str(f["slug"]) == owner) return ($"/fields/{i}/choices", f["choices"] as JsonArray ?? [], null);
                return ("", null, $"There is no field '{owner}'.");
            case "statuses" or "transitions":
                return ("/" + name, root[name] as JsonArray, null);
            case "effects":
                var transitions = root["transitions"] as JsonArray ?? [];
                for (var i = 0; i < transitions.Count; i++)
                    if (transitions[i] is JsonObject t && Str(t["slug"]) == owner) return ($"/transitions/{i}/effects", t["effects"] as JsonArray ?? [], null);
                return ("", null, $"There is no transition '{owner}'.");
            default:
                return ("", null, $"'{name}' is not a designer list.");
        }
    }

    /// <summary>
    /// The definition of a reference with its draft (otherwise its published version) and its published version, parsed. SCRUM-1315: an old key held by a
    /// container reads as its old document; the summary is the container's row (its id and revision), under the old kind and key
    /// (<see cref="ServedDefinitions"/>).
    /// </summary>
    internal async Task<(DefinitionSummary? Found, JsonObject? Current, JsonObject? Published)> ReadAsync(string reference)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return (null, null, null);
        var current = await ServedDefinitions.CurrentAsync(definitions, served);
        var published = await ServedDefinitions.PublishedAsync(definitions, served.Row) is { } p
            ? ServedDefinitions.Parse(served.DocumentIn(p.PayloadJson)) : null;
        return (served.Summary, current?.Root, published);
    }

    private async Task<DefinitionSummary?> FindAsync(string reference)
    {
        var parts = (reference ?? "").Split(':', 3);
        if (parts.Length != 3 || parts[2].Length == 0) return null;
        var page = await definitions.ListAsync(new DefinitionListQuery(parts[1], parts[0], parts[2], null, [], 1, 50));
        return page.Items.FirstOrDefault(d => d.Kind == parts[1] && d.Key == parts[2] && d.AppKey == parts[0]);
    }

    /// <summary>Changes the open draft of a definition (opened from the published version when there is none) and saves it; the change answers the first
    /// problem or null.</summary>
    internal Task<(bool Success, string? Error)> EditAsync(string reference, string actor, string summary, Func<JsonObject, string?> change)
        => EditAsync(reference, actor, summary, (root, _) => change(root));

    /// <summary>SCRUM-1265: as above; <paramref name="change"/> also gets the published version (null when there is none), so an item that is not published
    /// yet may be renamed.</summary>
    internal Task<(bool Success, string? Error)> EditAsync(string reference, string actor, string summary, Func<JsonObject, JsonObject?, string?> change)
        => ServedDefinitions.EditAsync(definitions, reference, actor, summary, change);

    internal static (bool Success, string? Error) Answer<T>(DefinitionOutcome<T> outcome) => ServedDefinitions.Answer(outcome);

    // ------------------------------------------------------------------ values

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string? Str(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    internal static bool Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>A switch or a yes/no text of a form: true, on, yes or 1.</summary>
    internal static bool IsOn(string? value) => Clean(value)?.ToLowerInvariant() is "true" or "on" or "yes" or "1";

    internal static JsonNode? ParseOrNull(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }

    internal static (string En, string Fa) Texts(JsonNode? node) => node is JsonObject o ? (Str(o["en"]) ?? "", Str(o["fa"]) ?? "")
        : (Str(node) ?? "", Str(node) ?? "");

    /// <summary>A label: the title in the language asked (fa or en; the other one when it is missing) and the slug.</summary>
    internal static string Label(string slug, JsonNode? title, string? culture)
    {
        var (en, fa) = Texts(title);
        var text = (culture ?? "").StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? (fa.Length > 0 ? fa : en) : (en.Length > 0 ? en : fa);
        return text.Length == 0 ? slug : $"{text} ({slug})";
    }

    /// <summary>A value as the text of a form field or a grid cell: a text as it is, anything else as JSON; nothing as the empty text.</summary>
    internal static string Show(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => node.ToJsonString(),
    };

    internal static string Join(JsonNode? node) => node is JsonArray a ? string.Join(", ", a.Select(Str).OfType<string>()) : Str(node) ?? "";

    private static string Size(JsonObject o)
    {
        if (o["maxLength"] is JsonValue m) return m.ToJsonString();
        if (o["precision"] is JsonValue p) return p.ToJsonString() + (o["scale"] is JsonValue s ? "," + s.ToJsonString() : "");
        return "";
    }

    private static string? SetInt(JsonObject target, string name, string? text, int min, int max)
    {
        var value = Clean(text);
        if (value is null) { target.Remove(name); return null; }
        if (!int.TryParse(FormDigits(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < min || n > max)
            return $"{name} is a whole number from {min} to {max}.";
        target[name] = n;
        return null;
    }

    /// <summary>The default of a field in its type: a number for number and decimal, true or false for bool, a text otherwise; empty removes it.</summary>
    private static string? SetDefault(JsonObject field, string type, string? text)
    {
        var value = Clean(text);
        if (value is null) { field.Remove("default"); return null; }
        // SCRUM-1420: a default the engine works out (the next number) stays as it is
        if (field["default"] is JsonObject worked && worked.ToJsonString() == value) return null;
        switch (type)
        {
            case "number" or "decimal":
                if (!decimal.TryParse(FormDigits(value), NumberStyles.Number, CultureInfo.InvariantCulture, out var n))
                    return $"The default '{value}' is not a number (digits and a dot).";
                field["default"] = n == decimal.Truncate(n) && n >= long.MinValue && n <= long.MaxValue ? JsonValue.Create((long)n) : JsonValue.Create(n);
                return null;
            case "bool":
                var b = value.ToLowerInvariant() switch { "true" or "yes" or "1" => (bool?)true, "false" or "no" or "0" => false, _ => null };
                if (b is null) return $"The default '{value}' is not yes or no (true or false).";
                field["default"] = b.Value;
                return null;
            default:
                field["default"] = value;
                return null;
        }
    }

    /// <summary>A list of role names from a comma separated text (empty removes it).</summary>
    internal static string? SetRoles(JsonObject target, string name, string? text)
    {
        var roles = (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        if (roles.Count == 0) { target.Remove(name); return null; }
        if (roles.Count > MaxRoles || roles.Any(r => r.Length > 256)) return $"{name} names at most {MaxRoles} roles.";
        target[name] = new JsonArray(roles.Select(r => (JsonNode?)JsonValue.Create(r)).ToArray());
        return null;
    }

    /// <summary>Persian and Arabic-Indic digits as ASCII digits.</summary>
    private static string FormDigits(string s)
    {
        var chars = s.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (chars[i] is >= '۰' and <= '۹') chars[i] = (char)('0' + chars[i] - '۰');
            else if (chars[i] is >= '٠' and <= '٩') chars[i] = (char)('0' + chars[i] - '٠');
        return new string(chars);
    }
}
