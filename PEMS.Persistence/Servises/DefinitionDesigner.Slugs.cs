using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>The lists whose items have a slug (<see cref="Slug"/>): the fields and choices of a model, the statuses, transitions and effects of a
/// workflow.</summary>
public sealed partial class DefinitionDesigner
{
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
                Size(o), On(o["required"]),
                Show(o["default"]), Str(o["target"]) ?? "", Str(o["formula"]) ?? "", Join(o["read"]), Join(o["write"]), (o["choices"] as JsonArray)?.Count ?? 0,
                On(o["retired"]), !effect && slug.Length > 0 && publishedSlugs.Contains(slug), effect ? Describe(o) : Str(o["help"]?["en"]) ?? "",
                Join(o["from"]), Str(o["to"]) ?? "", Join(o["roles"]), Str(o["condition"]) ?? "", (o["effects"] as JsonArray)?.Count
                    ?? 0, On(o["initial"]), On(o["final"])));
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
        var o = self.Length == 0 ? null : BySlug(items ?? [], self);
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
                Str(o?["type"]) ?? "", Show(o?["maxLength"]), Show(o?["precision"]), Show(o?["scale"]), On(o?["required"]) ? "true"
                    : "", Show(o?["default"]), Str(o?["target"]) ?? "",
                Str(o?["formula"]) ?? "", Join(o?["read"]), Join(o?["write"]), helpEn, helpFa,
                o?["from"] is JsonArray from ? string.Join(",", from.Select(Str).OfType<string>()) : "", Str(o?["to"])
                    ?? "", Join(o?["roles"]), Str(o?["condition"]) ?? "",
                On(o?["initial"]) ? "true" : "", On(o?["final"]) ? "true" : "",
                // The edit form freezes the slug only then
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
        var options = (await AllAsync(SlugKinds.Model)).Where(d => Slug.TryParseKey(SlugKinds.Model, d.Key, out _, out _, out _))
            .OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => new SlugOption(d.Key, Label(d.Key, ParseOrNull(d.TitleJson), culture))).ToList();
        if (store is null) return options;
        // The platform tables the shipped lookups point to, so a field that points to one shows its name and keeps it
        var models = await store.ListPublishedAsync(SlugKinds.Model);
        var table = DefinitionChanges.IsPersian(culture) ? "جدول سامانه" : "platform table";
        options.AddRange(ModelTargets.PlatformTargets(models).Select(t => new SlugOption(t, Label(table, ModelTargets.Title(t, models), culture))));
        return options;
    }

    public Task<(bool Success, string? Error)> RemoveItemAsync(string reference, string list, string slug, string actor)
        => EditAsync(reference, actor, $"Designer: remove {slug}", (root, published) =>
        {
            if (ListOf(root, list, null).Items is not { } items || BySlug(items, slug) is not { } item) return Gone;
            if (published is not null && Slug.SlugsIn(ListOf(published, list, null).Items).Contains(slug, StringComparer.Ordinal))
            {
                if (On(item["retired"])) item.Remove("retired"); else item["retired"] = true;
                return null;
            }
            items.Remove(item);
            if (list == "statuses") Forget(root["transitions"] as JsonArray ?? [], slug);
            return null;
        });

    /// <summary>Steps no longer leave or reach a status that is gone; one that has no other end goes with it.</summary>
    private static void Forget(JsonArray steps, string status)
    {
        foreach (var step in steps.OfType<JsonObject>().ToList())
        {
            var from = step["from"] as JsonArray ?? [];
            foreach (var left in from.Where(f => Str(f) == status).ToList()) from.Remove(left);
            if (from.Count == 0 || Str(step["to"]) == status) steps.Remove(step);
        }
    }

    /// <summary>The model of a workflow reference (a workflow has its model's key); any other reference as it is.</summary>
    public static string ModelOf(string reference)
        => (reference ?? "").Split(':', 3) is [var app, SlugKinds.Workflow or DefinitionSections.Flow, var key]
            ? $"{app}:{SlugKinds.Model}:{key}" : reference ?? "";

    /// <summary>The reference of the workflow of the model at <paramref name="reference"/> (its own for a workflow), so a part of the model
    /// names its statuses.</summary>
    internal static string WorkflowOf(string reference)
        => (reference ?? "").Split(':', 3) is [var app, SlugKinds.Model, var key]
            ? $"{app}:{SlugKinds.Workflow}:{key.Replace(ServedDefinitions.StoredMark, "", StringComparison.Ordinal)}" : reference ?? "";

    /// <summary>
    /// Adds (<paramref name="self"/> empty) or renames an item of a slug list: the slug is made from the English name when it is not given, it must be free
    /// among the siblings (and not reserved for its kind), and an existing item keeps its slug. <paramref name="more"/> sets the item's own properties (an
    /// error stops the edit). With <paramref name="published"/> (the slugs of the published version), an existing item that is not published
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
            if (BySlug(items, own) is not { } there) return $"There is no {kind} '{own}'.";
            target = there;
            if (published is not null && Rename(items, target, kind, siblings, slug, published).Problem is { } refused) return refused;
        }
        target["title"] = InBoth(titleEn, titleFa);
        return more(target);
    }

    /// <summary>
    /// An item that is not published yet takes <paramref name="slug"/>, which followed its English name in the edit form,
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

    /// <summary>A field of a model was renamed before it was published: the model's title field and its indexes follow.</summary>
    internal static void FollowFieldRename(JsonObject model, string old, string now)
    {
        if (Str(model["titleField"]) == old) model["titleField"] = now;
        foreach (var index in Items(model, "indexes"))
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

    private static string Size(JsonObject o)
    {
        if (o["maxLength"] is JsonValue m) return m.ToJsonString();
        if (o["precision"] is JsonValue p) return p.ToJsonString() + (o["scale"] is JsonValue s ? "," + s.ToJsonString() : "");
        return "";
    }
}
