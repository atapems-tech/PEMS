using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1259: the model designer: its fields and their choices.</summary>
public sealed partial class KindDesigner
{
    public async Task<(bool Success, string? Error)> SaveModelFieldAsync(string reference, string? self, string? slug, string titleEn, string titleFa, string type, string? maxLength, string? precision,
        string? scale, string? required, string? defaultValue, string? target, string? formula, string? readRoles, string? writeRoles, string? helpEn, string? helpFa, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A field has its name in English and in Persian.");
        var kind = Clean(type);
        if (kind is null || !FieldTypes.Contains(kind)) return (false, "The type is one of " + string.Join(", ", FieldTypes) + ".");
        if (Clean(helpEn) is null != (Clean(helpFa) is null)) return (false, "The help is given in English and in Persian, or not at all.");
        var (found, _, published) = await ReadAsync(reference);
        if (found is null) return (false, $"The definition {reference} does not exist.");
        if (found.Kind != SlugKinds.Model) return (false, "Fields belong to a model.");
        var publishedFields = (published?["fields"] as JsonArray ?? []).OfType<JsonObject>().ToList();

        return await EditAsync(reference, actor, "Designer: field " + (Clean(self) ?? Clean(slug) ?? Slug.FromName(titleEn)), root =>
        {
            if (root["fields"] is not JsonArray fields) root["fields"] = fields = [];
            var own = Clean(self);
            JsonObject field;
            if (own is null)
            {
                var s = Clean(slug) ?? Slug.FromName(titleEn);
                var check = Slug.Check(SlugKinds.Field, s, Slug.SlugsIn(fields).ToList());
                if (!check.Available) return Refusal("field", check, "the fields of the model");
                field = new JsonObject { ["slug"] = s };
                fields.Add(field);
            }
            else
            {
                field = fields.OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == own)!;
                if (field is null) return $"The model has no field '{own}'.";
                var was = publishedFields.FirstOrDefault(f => Str(f["slug"]) == own);
                if (was is not null && Str(was["type"]) is { } before && before != kind) return $"The field '{own}' is published as {before}; a published field keeps its type (add a new field instead).";
                // SCRUM-1265: a field that is not published yet takes the slug that followed its English name; the model's own references to it follow
                var (old, refused) = Rename(fields, field, SlugKinds.Field, "the fields of the model", slug, publishedFields.Select(f => Str(f["slug"])).OfType<string>().ToList());
                if (refused is not null) return refused;
                if (old is not null) FollowFieldRename(root, old, Str(field["slug"])!);
            }

            field["title"] = new JsonObject { ["en"] = titleEn.Trim(), ["fa"] = titleFa.Trim() };
            field["type"] = kind;
            if (Clean(helpEn) is { } he) field["help"] = new JsonObject { ["en"] = he, ["fa"] = Clean(helpFa) }; else field.Remove("help");

            var problem = SetInt(field, "maxLength", kind == "text" ? maxLength : null, 1, 4000)
                ?? SetInt(field, "precision", kind == "decimal" ? precision : null, 1, 38)
                ?? SetInt(field, "scale", kind == "decimal" ? scale : null, 0, 38);
            if (problem is not null) return problem;
            if (kind == "lookup")
            {
                var to = Clean(target);
                if (!Slug.TryParseKey(SlugKinds.Model, to, out _, out _, out _)) return "A lookup names the model it points to as module.model (slugs).";
                field["target"] = to;
            }
            else field.Remove("target");

            if (IsOn(required)) field["required"] = true; else field.Remove("required");
            problem = SetDefault(field, kind, defaultValue);
            if (problem is not null) return problem;
            var formulaText = Clean(formula);
            if (formulaText is { Length: > MaxFormula }) return $"A formula is at most {MaxFormula} characters.";
            if (formulaText is null) field.Remove("formula"); else field["formula"] = formulaText;
            return SetRoles(field, "read", readRoles) ?? SetRoles(field, "write", writeRoles);
        });
    }

    public async Task<(bool Success, string? Error)> SaveModelChoiceAsync(string reference, string item, string? self, string? slug, string titleEn, string titleFa, string actor)
    {
        if (Clean(titleEn) is null || Clean(titleFa) is null) return (false, "A choice has its name in English and in Persian.");
        var parent = Clean(item);
        if (parent is null) return (false, "A choice belongs to a field.");
        return await EditAsync(reference, actor, $"Designer: choice of {parent}", (root, published) =>
        {
            var field = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == parent);
            if (field is null) return $"The model has no field '{parent}'.";
            if (field["choices"] is not JsonArray choices) field["choices"] = choices = [];
            var publishedChoices = Slug.SlugsIn((published?["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == parent)?["choices"]);
            return SaveNamed(choices, SlugKinds.Choice, "the choices of the field", self, slug, titleEn, titleFa, _ => null, publishedChoices);
        });
    }

    public Task<(bool Success, string? Error)> RetireRowAsync(string rowId, string actor)
    {
        var parts = (rowId ?? "").Split('|', 3);
        if (parts.Length != 3 || !parts[1].StartsWith('/') || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var index)) return Task.FromResult((false, (string?)"The row is not one of a designer list."));
        return EditAsync(parts[0], actor, "Designer: retire " + parts[1] + "/" + parts[2], root =>
        {
            if (JsonPointer.Resolve(root, parts[1]) is not JsonArray list || index >= list.Count || list[index] is not JsonObject o) return "The row is no longer in the draft.";
            if (Bool(o["retired"])) o.Remove("retired"); else o["retired"] = true;
            return null;
        });
    }
}
