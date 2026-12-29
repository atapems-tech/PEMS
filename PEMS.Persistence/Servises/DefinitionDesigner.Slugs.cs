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
            var slug = Str(o["slug"]) ?? Str(o["kind"]) ?? "";   // an effect has no slug: its kind
            var (en, fa) = Texts(o["title"] ?? o["text"]);
            rows.Add(new SlugItemRow(reference + "|" + pointer + "|" + i.ToString(CultureInfo.InvariantCulture), i, slug, en, fa, On(o["retired"]),
                publishedSlugs.Contains(slug)));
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
        SlugItemValues values = (list ?? "").Trim() switch
        {
            "fields" => await FieldValuesAsync(reference, items, o, culture),
            "choices" => new ChoiceItemValues(Str(o?["value"]) ?? "", Word(IsNumber(FieldOf(current, Clean(item))))),
            "statuses" => new StatusItemValues(Word(On(o?["initial"])), Word(On(o?["final"])), Str(o?["tone"]) ?? "auto"),
            "transitions" => await TransitionValuesAsync(reference, o, culture),
            _ => new SlugItemValues(),
        };
        return
        [
            values with
            {
                Ref = reference, Module = module ?? "", Model = modelSlug, Item = (item ?? "").Trim(), Self = o is null ? "" : self,
                Slug = o is null ? "" : self, TitleEn = en, TitleFa = fa, Taken = string.Join(",", siblings),
                Published = Word(o is not null && Slug.SlugsIn(publishedItems).Contains(self, StringComparer.Ordinal)),
            },
        ];
    }

    private static string Word(bool yes) => yes ? "true" : "";

    private async Task<FieldItemValues> FieldValuesAsync(string reference, JsonArray? items, JsonObject? o, string? culture)
    {
        var (helpEn, helpFa) = Texts(o?["help"]);
        var reason = o is null ? null : await FixedReasonAsync(reference, $"/fields/{items!.IndexOf(o)}/type", culture);
        var (choicesModule, choicesModel, choicesField) = NamedChoices(o);
        return new FieldItemValues
        {
            Type = Str(o?["type"]) ?? "", MaxLength = Show(o?["maxLength"]), Precision = Show(o?["precision"]), Scale = Show(o?["scale"]),
            Required = Word(On(o?["required"])), DefaultValue = Show(o?["default"]), Target = Str(o?["target"]) ?? "", Formula = Str(o?["formula"]) ?? "",
            ReadRoles = Join(o?["read"]), WriteRoles = Join(o?["write"]), HelpEn = helpEn, HelpFa = helpFa, Choices = ChoiceLines(o?["choices"]),
            Chosen = Word(o?["choices"] is not null), FixedType = reason is null ? "" : Str(o?["type"]) ?? "", FixedReason = reason ?? "",
            ChoicesOf = Str(o?["choices"]) ?? "", ChoicesModule = choicesModule, ChoicesModel = choicesModel, ChoicesField = choicesField,
        };
    }

    private async Task<TransitionItemValues> TransitionValuesAsync(string reference, JsonObject? o, string? culture)
    {
        var condition = Str(o?["condition"]);
        var rows = ConditionRows.Read(condition);
        return new TransitionItemValues(o?["from"] is JsonArray from ? string.Join(",", from.Select(Str).OfType<string>()) : "", Str(o?["to"]) ?? "",
            Join(o?["roles"]), rows is null ? condition ?? "" : "", rows?.Any == true ? "any" : "all", ConditionRows.ToLines(rows?.Rows ?? []),
            o?["effects"] is JsonArray effects ? await EffectLinesAsync(reference, effects, culture) : "");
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
        var table = Say(DefinitionChanges.IsPersian(culture), "designer.platformTable");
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
        => (reference ?? "").Split(':', 3) is [var app, SlugKinds.Flow, var key]
            ? $"{app}:{SlugKinds.Model}:{key}" : reference ?? "";

    /// <summary>The reference of the workflow of the model at <paramref name="reference"/> (its own for a workflow), so a part of the model
    /// names its statuses.</summary>
    internal static string WorkflowOf(string reference)
        => (reference ?? "").Split(':', 3) is [var app, SlugKinds.Model, var key]
            ? $"{app}:{SlugKinds.Flow}:{key.Replace(ServedDefinitions.StoredMark, "", StringComparison.Ordinal)}" : reference ?? "";

    /// <summary>
    /// Adds (<paramref name="self"/> empty) or renames an item of a slug list: the slug is made from the English name when it is not given, it must be free
    /// among the siblings (and not reserved for its kind), and an existing item keeps its slug. <paramref name="more"/> sets the item's own properties (an
    /// error stops the edit). With <paramref name="published"/> (the slugs of the published version), an existing item that is not published
    /// takes <paramref name="slug"/> (see <see cref="Rename"/>).
    /// </summary>
    internal static string? SaveNamed(JsonArray items, string kind, string? self, string? slug, string titleEn, string titleFa,
        Func<JsonObject, string?> more,
        IReadOnlyCollection<string>? published = null)
    {
        var own = Clean(self);
        JsonObject target;
        if (own is null)
        {
            var s = Clean(slug) ?? Slug.FromName(titleEn);
            var check = Slug.Check(kind, s, Slug.SlugsIn(items).ToList());
            if (!check.Available) return Refusal(check);
            target = new JsonObject { ["slug"] = s };
            items.Add(target);
        }
        else
        {
            if (BySlug(items, own) is not { } there) return Say("designer.noItem", own);
            target = there;
            if (published is not null && Rename(items, target, kind, slug, published).Problem is { } refused) return refused;
        }
        target["title"] = InBoth(titleEn, titleFa);
        return more(target);
    }

    /// <summary>
    /// An item that is not published yet takes <paramref name="slug"/>, which followed its English name in the edit form,
    /// when it is free among the siblings; a published item keeps its slug (the schema, addresses and permissions hang on it), so only its title changes.
    /// Answers the old slug when the item was renamed, or the refusal.
    /// </summary>
    internal static (string? Old, string? Problem) Rename(JsonArray items, JsonObject target, string kind, string? slug, IReadOnlyCollection<string> published)
    {
        var own = Str(target["slug"]);
        var wanted = Clean(slug);
        if (own is null || wanted is null || wanted == own || published.Contains(own)) return (null, null);
        var check = Slug.Check(kind, wanted, Slug.SlugsIn(items).Where(x => x != own).ToList());
        if (!check.Available) return (null, Refusal(check));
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

    internal static string Refusal(SlugCheck check) => check.Problem switch
    {
        SlugProblem.Empty => Say("designer.slugEmpty"),
        SlugProblem.Format => Say("designer.slugShape", check.Slug, Slug.MaxLength),
        SlugProblem.Reserved => Say("designer.slugReserved", check.Slug) + Free(check),
        SlugProblem.Taken => Say("designer.slugTaken", check.Slug) + Free(check),
        _ => Say("designer.slugRefused", check.Slug),
    };

    private static string Free(SlugCheck check) => check.Suggestion is { } free ? " " + Say("designer.slugFree", free) : "";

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
                return ("", null, Say("designer.noField", owner));
            case "statuses" or "transitions":
                return ("/" + name, root[name] as JsonArray, null);
            case "effects":
                var transitions = root["transitions"] as JsonArray ?? [];
                for (var i = 0; i < transitions.Count; i++)
                    if (transitions[i] is JsonObject t && Str(t["slug"]) == owner) return ($"/transitions/{i}/effects", t["effects"] as JsonArray ?? [], null);
                return ("", null, Say("designer.noTransition", owner));
            default:
                return ("", null, Say("designer.notADesignerList", name));
        }
    }
}
