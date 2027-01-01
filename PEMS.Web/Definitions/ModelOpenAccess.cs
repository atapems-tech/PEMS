using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// Three inputs of a model for a module whose pages any signed-in user opens today, so that converting it neither narrows nor widens access. Stored definitions
// are not touched. a lookup field's "labelWith".

/// <summary>The verbs of a model any signed-in user may use (<c>everyone</c>).</summary>
public static class ModelOpenAccess
{
    public const string Property = "everyone";
    public const string Read = "read", Create = "create", Edit = "edit", Steps = "steps", Delete = "delete";
    public static readonly IReadOnlyList<string> Verbs = [Read, Create, Edit, Steps, Delete];

    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The verbs a model payload opens (none when it declares no <c>everyone</c>).</summary>
    public static IReadOnlySet<string> Of(JsonObject? root)
        => root?[Property] is JsonArray list ? list.Select(Str).OfType<string>().Where(v => Verbs.Contains(v)).ToHashSet(StringComparer.Ordinal) : None;

    /// <summary>The definition check: <c>everyone</c> lists read, create, edit and/or steps, once each.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
        => errors.ExpectWords(root[Property], Verbs, "/" + Property,
            $"everyone lists {string.Join(", ", Verbs)}, once each: what any signed-in user may do without a permission.");

    /// <summary>The permission a step <paramref name="transition"/> of the model needs: <c>m.x.{transition}</c>, or none when everyone takes steps (the flow's
    /// roles and candidates still decide).</summary>
    public static string? StepPermission(RecordModel type, string transition, bool required = false)
    {
        if (type.Everyone.Contains(Steps) && !required) return null;
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        return ModelRecords.Permission(module, model, transition);
    }

    /// <summary>Removes, in place and at any depth, the permission properties (<c>permission</c>, <c>newPermission</c>, <c>editPermission</c>,...) a derived
    /// part left empty: everyone may.</summary>
    public static void Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Where(p => p.Value is null && (p.Key == "permission" || p.Key.EndsWith("Permission", StringComparison.Ordinal)))
                    .Select(p => p.Key).ToList()) o.Remove(key);
                foreach (var (_, child) in o) Strip(child);
                break;
            case JsonArray a:
                foreach (var child in a) Strip(child);
                break;
        }
    }
}

/// <summary>The derived verbs a model turns off (<c>derivedOff</c>).</summary>
public static class ModelDerivedOff
{
    public const string Property = "derivedOff";
    public const string Create = "create", Edit = "edit", Delete = "delete", Export = "export", Toggle = "toggle";
    /// <summary>The derived step action <c>m.x.transition</c> (and its API): the flow then moves only through the model's own actions (their writes and
    /// checks).</summary>
    public const string Transition = "transition";
    /// <summary>The derived reads: no derived list or detail page, no derived rows (<c>GET /api/v1/m/x</c>, <c>/d/m.x</c>) and no derived choices
    /// (<c>m.x.options</c>, <c>m.x.f.options</c>), so the rows are read only through the model's own sources, each with its own right.</summary>
    public const string Read = "read";
    public static readonly IReadOnlyList<string> Verbs = [Create, Edit, Delete, Export, Toggle, Transition, Read];

    /// <summary>The same said the other way round: <c>none</c>, one verb the model gives (<c>read</c>), or a list of them; every other verb is off.</summary>
    public const string Given = "derived", Nothing = "none";

    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    private static IReadOnlyList<string>? GivenOf(JsonObject? root) => root?[Given] switch
    {
        JsonArray list => list.Select(Str).OfType<string>().ToList(),
        JsonValue word when Str(word) is { } one => one == Nothing ? [] : [one],
        _ => null,
    };

    private static IReadOnlySet<string> OffIn(JsonObject? root)
        => GivenOf(root) is { } given ? Verbs.Except(given).ToHashSet(StringComparer.Ordinal)
            : root?[Property] is JsonArray list ? list.Select(Str).OfType<string>().Where(Verbs.Contains).ToHashSet(StringComparer.Ordinal)
            : None;

    /// <summary>The verbs a model payload turns off (none when it declares no <c>derivedOff</c>).</summary>
    public static IReadOnlySet<string> Of(JsonObject? root)
    {
        var off = OffIn(root);
        // a model on a table without an active column ("is-active": null) offers no active switch
        return (root?["adopt"] as JsonObject)?["system"] is JsonObject system && system.ContainsKey("is-active") && system["is-active"] is null
            && !off.Contains(Toggle)
            ? off.Append(Toggle).ToHashSet(StringComparer.Ordinal) : off;
    }

    /// <summary>The definition check: <c>derivedOff</c> lists the verbs that are off, or <c>derived</c> says the ones that are given; never both.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        var verbs = string.Join(", ", Verbs);
        errors.ExpectWords(root[Property], Verbs, "/" + Property,
            $"derivedOff lists {verbs}, once each: the verbs the derived pages, form and API do not offer.");
        if (root[Given] is not { } given) return;
        if (root[Property] is not null) errors.WrongType("/" + Given, "A model says derived or derivedOff, not both.");
        if (given is JsonArray)
            errors.ExpectWords(given, Verbs, "/" + Given, $"derived lists {verbs}, once each: the verbs the derived pages, form and API offer.");
        else if (Str(given) is not { } word || word != Nothing && !Verbs.Contains(word))
            errors.WrongType("/" + Given, $"derived is {Nothing}, one of {verbs}, or a list of them.");
    }

    private static string Button(string verb) => verb == Create ? "new" : verb;

    /// <summary>The arrangement of a derived list or detail page with the buttons of the verbs turned off left out (as if the list screen did not name
    /// them).</summary>
    public static ScreenArrangement Apply(ModelInfo model, ScreenArrangement arrangement)
    {
        if (model.DerivedOff.Count == 0) return arrangement;
        var off = model.DerivedOff.Select(Button).ToHashSet(StringComparer.Ordinal);
        var offered = ScreenArrangement.ButtonNames.Where(arrangement.Offers).Where(b => !off.Contains(b)).ToList();
        var modes = model.DerivedOff.Contains(Create) || model.DerivedOff.Contains(Edit)
            ? (arrangement.Modes ?? ScreenArrangement.ModeNames).Where(m => !model.DerivedOff.Contains(m)).ToList()
            : arrangement.Modes;
        return arrangement with { Buttons = offered, Modes = modes };
    }

    /// <summary>The form offer of the derived pages with the modes turned off left out.</summary>
    public static FormOffer Apply(ModelInfo model, FormOffer offer)
        => model.DerivedOff.Count == 0 ? offer
            : new FormOffer(offer.Create && !model.DerivedOff.Contains(Create), offer.Edit && !model.DerivedOff.Contains(Edit));

    /// <summary>The exposure of the derived save with the modes turned off left out. Null exposure stays null when nothing is turned off.</summary>
    public static SaveExposure? Apply(ModelInfo model, SaveExposure? exposure)
    {
        if (!model.DerivedOff.Contains(Create) && !model.DerivedOff.Contains(Edit)) return exposure;
        var all = model.Fields.Where(ModelDefaults.Saved).Select(f => f.Slug).ToList();
        var full = exposure ?? new SaveExposure(all, all);
        return full with { Create = model.DerivedOff.Contains(Create) ? null : full.Create, Edit = model.DerivedOff.Contains(Edit) ? null : full.Edit };
    }
}

/// <summary>A lookup to a platform entity whose label is read with the model's read right (<c>"labelWith": "model"</c>).</summary>
public static class ModelLabelWith
{
    public const string Property = "labelWith";
    public const string Model = "model";

    public static bool Of(JsonObject field) => Str(field[Property]) == Model;

    /// <summary>The definition check of a field: <c>labelWith</c> is <c>model</c>, on a lookup with its <c>targetLabel</c>.</summary>
    public static void Validate(JsonObject field, string at, List<DefinitionFieldError> errors)
        => errors.Expect(field[Property], word => Str(word) == Model && Str(field["type"]) == "lookup"
            && Str(field["targetLabel"]) is not null, at + "/" + Property,
            "labelWith is model, on a lookup with its targetLabel: the label and the choices are read with the model's read right.");

    /// <summary>Whether a reader of the model may read <paramref name="names"/> of the row <paramref name="field"/> points to.</summary>
    public static bool Covers(RecordField? field, RecordModel target, IReadOnlyCollection<string> names)
        => field is { Type: "lookup", LabelByModel: true, TargetLabel: { } own } && field.Target == target.Key && names.Count > 0
            && names.All(RecordLookups.Names(own).Contains)
           && (!target.Fixed || names.All(n => target.FixedLabels.Contains(n.Split('.')[0])));
}
