using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (E6, E6b, E6c of the MOC pilot): three inputs of a model for a module whose pages any signed-in user opens today, so that converting it neither narrows nor widens access.
//   "everyone": ["read", "create", "edit", "steps"]   (section access.everyone)
//       the listed verbs need no permission: the model's read, create and edit permissions are none (RecordType, ModelInfo), the derived parts name none, and a step of its flow needs no
//       m.x.{transition} permission. Everything else still decides: the definition grants (a deny wins), field read/write roles, rowAccess, and in the flow the transition's roles, the
//       responsible candidates, separation of duties, conditions and guards. Delete is opened only when listed (SCRUM-1250, Tasks: the gate of the action then decides).
//   "derivedOff": ["create", "edit", "delete", "export", "toggle", "transition", "read"]   (section access.derivedOff)
//       the derived parts (DerivedModelStore) offer none of the listed verbs: no derived delete, export or toggle action (so DELETE /api/m/x/{id} and GET /api/m/x/export are 404), the derived
//       save and form offer no listed mode (POST or PUT /api/m/x is refused), and the derived list and detail pages show no button for them. Stored definitions are not touched.
//   a lookup field's "labelWith": "model"   (in fields)
//       the label of the platform entity the lookup points to (its targetLabel, nothing else) and its derived choices m.x.f.options are read with the model's read right instead of the
//       entity's, so a reader of the model sees the name of a discipline or project without the right of those tables.
// Nothing here names a module.

/// <summary>SCRUM-1250 (E6): the verbs of a model any signed-in user may use (<c>everyone</c>).</summary>
public static class ModelOpenAccess
{
    public const string Property = "everyone";
    public const string Read = "read", Create = "create", Edit = "edit", Steps = "steps", Delete = "delete";
    public static readonly IReadOnlyList<string> Verbs = [Read, Create, Edit, Steps, Delete];

    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The verbs a model payload opens (none when it declares no <c>everyone</c>).</summary>
    public static IReadOnlySet<string> Of(JsonObject? root)
        => root?[Property] is JsonArray list ? list.Select(EntityJson.Str).OfType<string>().Where(v => Verbs.Contains(v)).ToHashSet(StringComparer.Ordinal) : None;

    /// <summary>The definition check: <c>everyone</c> lists read, create, edit and/or steps, once each.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Property] is not { } node) return;
        if (node is not JsonArray list || list.Count == 0 || list.Any(v => EntityJson.Str(v) is not { } verb || !Verbs.Contains(verb)) || list.Select(EntityJson.Str).Distinct().Count() != list.Count)
            errors.Add(new("/" + Property, "wrong-type", "Def_Err_Type", $"everyone lists {string.Join(", ", Verbs)}, once each: what any signed-in user may do without a permission."));
    }

    /// <summary>
    /// The permission a step <paramref name="transition"/> of the model needs: <c>m.x.{transition}</c>, or none when everyone takes steps (the flow's roles and candidates still decide). A step
    /// that asks for its permission (<paramref name="required"/>, <c>requirePermission</c>) keeps it.
    /// </summary>
    public static string? StepPermission(RecordType type, string transition, bool required = false)
    {
        if (type.Everyone.Contains(Steps) && !required) return null;
        RecordSql.IsModelKey(type.Key, out var module, out var model);
        return ModelRecords.Permission(module, model, transition);
    }

    /// <summary>Removes, in place and at any depth, the permission properties (<c>permission</c>, <c>newPermission</c>, <c>editPermission</c>, ...) a derived part left empty: everyone may.</summary>
    public static void Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Where(p => p.Value is null && (p.Key == "permission" || p.Key.EndsWith("Permission", StringComparison.Ordinal))).Select(p => p.Key).ToList()) o.Remove(key);
                foreach (var (_, child) in o) Strip(child);
                break;
            case JsonArray a:
                foreach (var child in a) Strip(child);
                break;
        }
    }
}

/// <summary>SCRUM-1250 (E6c): the derived verbs a model turns off (<c>derivedOff</c>).</summary>
public static class ModelDerivedOff
{
    public const string Property = "derivedOff";
    public const string Create = "create", Edit = "edit", Delete = "delete", Export = "export", Toggle = "toggle";
    /// <summary>SCRUM-1250 (MOC fix round): the derived step action <c>m.x.transition</c> (and its API): the flow then moves only through the model's own actions (their writes and checks).</summary>
    public const string Transition = "transition";
    /// <summary>SCRUM-1086: the derived reads: no derived list or detail page, no derived rows (<c>GET /api/m/x</c>, <c>/d/m.x</c>) and no derived choices (<c>m.x.options</c>, <c>m.x.f.options</c>), so the
    /// rows are read only through the model's own sources, each with its own right.</summary>
    public const string Read = "read";
    public static readonly IReadOnlyList<string> Verbs = [Create, Edit, Delete, Export, Toggle, Transition, Read];

    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The verbs a model payload turns off (none when it declares no <c>derivedOff</c>).</summary>
    public static IReadOnlySet<string> Of(JsonObject? root)
    {
        var off = root?[Property] is JsonArray list ? list.Select(EntityJson.Str).OfType<string>().Where(v => Verbs.Contains(v)).ToHashSet(StringComparer.Ordinal) : None;
        // SCRUM-1250 (wave 2, P2): a model on a table without an active column ("is-active": null) offers no active switch
        return (root?["adopt"] as JsonObject)?["system"] is JsonObject system && system.ContainsKey("is-active") && system["is-active"] is null && !off.Contains(Toggle)
            ? off.Append(Toggle).ToHashSet(StringComparer.Ordinal) : off;
    }

    /// <summary>The definition check: <c>derivedOff</c> lists create, edit, delete, export and/or toggle, once each.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Property] is not { } node) return;
        if (node is not JsonArray list || list.Count == 0 || list.Any(v => EntityJson.Str(v) is not { } verb || !Verbs.Contains(verb)) || list.Select(EntityJson.Str).Distinct().Count() != list.Count)
            errors.Add(new("/" + Property, "wrong-type", "Def_Err_Type", $"derivedOff lists {string.Join(", ", Verbs)}, once each: the verbs the derived pages, form and API do not offer."));
    }

    /// <summary>The list button of each verb (<see cref="ScreenArrangement.ButtonNames"/>).</summary>
    private static string Button(string verb) => verb == Create ? "new" : verb;

    /// <summary>The arrangement of a derived list or detail page with the buttons of the verbs turned off left out (as if the list screen did not name them).</summary>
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
        => model.DerivedOff.Count == 0 ? offer : new FormOffer(offer.Create && !model.DerivedOff.Contains(Create), offer.Edit && !model.DerivedOff.Contains(Edit));

    /// <summary>
    /// The exposure of the derived save with the modes turned off left out: a model with no written form offers every field it can save in both modes (<see cref="ModelDefaults.SaveAction"/> without an exposure),
    /// so its turned-off mode is dropped from that. Null exposure stays null when nothing is turned off.
    /// </summary>
    public static SaveExposure? Apply(ModelInfo model, SaveExposure? exposure)
    {
        if (!model.DerivedOff.Contains(Create) && !model.DerivedOff.Contains(Edit)) return exposure;
        var all = model.Fields.Where(ModelDefaults.Saved).Select(f => f.Slug).ToList();
        var full = exposure ?? new SaveExposure(all, all);
        return full with { Create = model.DerivedOff.Contains(Create) ? null : full.Create, Edit = model.DerivedOff.Contains(Edit) ? null : full.Edit };
    }
}

/// <summary>SCRUM-1250 (E6b): a lookup to a platform entity whose label is read with the model's read right (<c>"labelWith": "model"</c>).</summary>
public static class ModelLabelWith
{
    public const string Property = "labelWith";
    public const string Model = "model";

    /// <summary>True when the field object asks for it.</summary>
    public static bool Of(JsonObject field) => EntityJson.Str(field[Property]) == Model;

    /// <summary>The definition check of a field: <c>labelWith</c> is <c>model</c>, on a lookup to a platform entity (<c>entity:Name</c>) with its <c>targetLabel</c>.</summary>
    public static void Validate(JsonObject field, string at, List<DefinitionFieldError> errors)
    {
        if (field[Property] is not { } node) return;
        if (EntityJson.Str(node) != Model || EntityJson.Str(field["type"]) != "lookup" || RecordEntityLookups.EntityName(EntityJson.Str(field["target"])) is null || EntityJson.Str(field["targetLabel"]) is null)
            errors.Add(new(at + "/" + Property, "wrong-type", "Def_Err_Type", "labelWith is model, on a lookup to a platform entity (entity:Name) with its targetLabel: the label and the choices are read with the model's read right."));
    }

    /// <summary>
    /// Whether a reader of <paramref name="type"/> may read the <paramref name="label"/> of <paramref name="entityName"/> through the lookup <paramref name="field"/>: the field is a lookup to that entity
    /// that asks for it, the label is the field's own targetLabel, and the reader may read the model (the caller's gate).
    /// </summary>
    public static bool Covers(RecordField? field, string entityName, string label)
        => field is { Type: "lookup", LabelByModel: true } && RecordEntityLookups.EntityName(field.Target) == entityName && field.TargetLabel is { } own && (own == label || RecordLookups.WithoutPaths(own) == label);

    /// <summary>
    /// SCRUM-1250 (wave 2, P6): the same for a label that reads several properties (a template, or one template per language): covered when each property is one the field's own targetLabel
    /// reads, so a lookup never reads more of the entity than the model's definition names.
    /// </summary>
    public static bool Covers(RecordField? field, string entityName, IReadOnlyList<string> properties)
        => field is { Type: "lookup", LabelByModel: true, TargetLabel: { } own } && RecordEntityLookups.EntityName(field.Target) == entityName
           && properties.Count > 0 && properties.All(RecordLookups.Names(own).Contains);
}
