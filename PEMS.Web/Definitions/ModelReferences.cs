using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (E1-A10, A8): a polymorphic reference of a model, a field that points to a row of one of several targets:
//   { "slug": "related", "type": "reference", "targets": [ "example.task", "work.work-order", "entity:Equipment" ], "title": { ... } }
// The value is "<target>/<id>" (desk.ticket/12), stored as nvarchar(160). A target is a model (m.x) or a platform entity (entity:Name). The lists label it through the lookup engine
// (RecordLookups), one read per target: a model by its title field, a platform entity by the lookup's label property, each with its own read rights.

/// <summary>The value of a reference field: its target and the row id.</summary>
public readonly record struct ReferenceValue(string Target, int Id)
{
    public override string ToString() => Target + "/" + Id.ToString(CultureInfo.InvariantCulture);
}

public static class ModelReferences
{
    public const string Type = "reference";
    public const int MaxTargets = 10;
    public const int MaxLength = 160;

    /// <summary>Whether a target is a model key m.x or a platform entity entity:Name.</summary>
    public static bool IsTarget(string? target)
        => target is not null && (RecordEntityLookups.EntityTarget.IsMatch(target) || Slug.TryParseKey(SlugKinds.Model, target, out _, out _, out _));

    /// <summary>The definition check of a reference field's <c>targets</c>: 1 to 10 distinct model keys or entity:Name; <c>targets</c> belongs to a reference field only.</summary>
    public static void Validate(JsonObject field, string at, List<DefinitionFieldError> errors)
    {
        var isReference = EntityJson.Str(field["type"]) == Type;
        if (!isReference)
        {
            if (field["targets"] is not null) errors.Add(new(at + "/targets", "not-applicable", "Def_Err_Type", "targets belongs to a reference field. | targets متعلق به فیلد ارجاع چندگانه است."));
            return;
        }
        if (field["targets"] is not JsonArray targets || targets.Count is 0 or > MaxTargets)
        {
            errors.Add(new(at + "/targets", "required", "Def_Err_Required", $"A reference names 1 to {MaxTargets} targets (module.model or entity:Name). | فیلد ارجاع چندگانه 1 تا {MaxTargets} مقصد نام می‌برد."));
            return;
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < targets.Count; i++)
            if (EntityJson.Str(targets[i]) is not { } target || !IsTarget(target) || !seen.Add(target))
                errors.Add(new($"{at}/targets/{i}", "unknown-target", "Def_Err_Type", "A target is a model (module.model) or a platform entity (entity:Name), named once. | مقصد یک مدل یا موجودیت سامانه است و یک بار نام برده می‌شود."));
    }

    /// <summary>The targets of a valid reference field node.</summary>
    public static IReadOnlyList<string>? TargetsOf(JsonObject field)
        => EntityJson.Str(field["type"]) == Type && field["targets"] is JsonArray targets ? targets.Select(EntityJson.Str).OfType<string>().Where(IsTarget).Distinct(StringComparer.Ordinal).ToList() : null;

    /// <summary>The value <c>target/id</c> read from text; null when it is not one (no slash, a target that is not one, an id that is not a positive whole number).</summary>
    public static ReferenceValue? Parse(string? text)
    {
        if (text is null) return null;
        var slash = text.LastIndexOf('/');
        if (slash <= 0) return null;
        var target = text[..slash];
        return IsTarget(target) && int.TryParse(text[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? new ReferenceValue(target, id) : null;
    }

    /// <summary>The value to store for <paramref name="field"/>: the canonical <c>target/id</c> of a value whose target the field lists; null when it does not fit.</summary>
    public static string? Fit(RecordField field, string? text)
        => Parse(text) is { } value && field.Targets?.Contains(value.Target, StringComparer.Ordinal) == true ? value.ToString() : null;

    /// <summary>The ids of the values grouped by target (a value that is not a reference is left out), so each target is read once.</summary>
    public static Dictionary<string, List<int>> Group(IEnumerable<object?> values)
    {
        var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var v in values)
            if (Parse(v as string) is { } r)
            {
                if (!groups.TryGetValue(r.Target, out var ids)) groups[r.Target] = ids = [];
                if (!ids.Contains(r.Id)) ids.Add(r.Id);
            }
        return groups;
    }
}
