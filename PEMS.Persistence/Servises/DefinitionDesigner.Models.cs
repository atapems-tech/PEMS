using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>The model designer: its fields and their choices.</summary>
public sealed partial class DefinitionDesigner
{
    public async Task<(bool Success, string? Error)> SaveModelFieldAsync(string reference, string? self, string? slug, string titleEn, string titleFa,
        string? type, string? maxLength, string? precision, string? scale, string? required, string? defaultValue, string? target, string? formula,
        string? readRoles, string? writeRoles, string? helpEn, string? helpFa, string actor,
        string? choices = null, string? values = null)
    {
        if (Unnamed("A field", titleEn, titleFa) is { } unnamed) return (false, unnamed);
        if (Halved("The help", helpEn, helpFa) is { } halved) return (false, halved);
        var (found, current, published) = await ReadAsync(reference);
        if (found is null) return (false, $"The definition {reference} does not exist.");
        if (found.Kind != SlugKinds.Model) return (false, "Fields belong to a model.");
        var now = Clean(type) is null && current is not null ? FieldOf(current, Clean(self)) : null;   // a form with a fixed type sends none: it stays
        var kind = Clean(type) ?? Str(now?["type"]);
        if (kind is null || !Slug.FieldTypes.Contains(kind)) return (false, "The type is one of " + string.Join(", ", Slug.FieldTypes) + ".");
        if (Clean(values) is not (null or "convert" or "empty"))
            return (false, "The values of a changed field are kept with convert "
                + "or left out with empty." + " | مقدارهای فیلدِ تغییرکرده با convert منتقل و با empty کنار گذاشته می‌شوند.");
        var publishedFields = Items(published, "fields").ToList();

        return await EditAsync(reference, actor, "Designer: field " + (Clean(self) ?? Clean(slug) ?? Slug.FromName(titleEn)), root =>
        {
            var fields = ListIn(root, "fields");
            if (fields.OfType<JsonObject>().Any(f => f["slug"] is null && f["name"] is not null))
                return "This model is written in the older form: change it in the general editor.";
            if (FieldToSave(root, fields, (self, slug, titleEn), publishedFields, out var field, out var was, out var draftType) is { } missing) return missing;

            field["title"] = InBoth(titleEn, titleFa);
            field["type"] = kind;
            Keep(field, "help", Clean(helpEn) is { } help ? InBoth(help, helpFa!) : null);

            if (SetSize(field, kind, maxLength, precision, scale) is { } size) return size;
            if (was is not null && ChangeType(root, published!, was, field, Clean(values), draftType) is { } unconfirmed) return unconfirmed;
            if (kind != "choice" && kind != draftType) field.Remove("choices");   // a text field may have choices too
            if (kind == "lookup")
            {
                var to = Clean(target) ?? Str(now?["target"]);
                if (!ModelTargets.IsTarget(to)) return NoTarget;
                field["target"] = to;
            }
            else field.Remove("target");
            if (choices is not null && (kind == "choice" || field["choices"] is not null && Clean(choices) is not null))
            {
                var publishedChoices = Slug.SlugsIn(BySlug(publishedFields, Str(field["slug"]))?["choices"])
                    .ToHashSet(StringComparer.Ordinal);
                if (SetChoices(field, choices, publishedChoices) is { } wrong) return wrong;
            }

            Keep(field, "required", IsOn(required) ? true : null);
            return SetDefault(field, kind, defaultValue) ?? SetFormula(field, formula) ?? SetRoles(field, "read", readRoles)
                ?? SetRoles(field, "write", writeRoles);
        });
    }

    /// <summary>The field the form saves: a new one with a free slug, or the one of the draft, renamed while it is not published. <paramref name="was"/> is the
    /// published field, <paramref name="draftType"/> the type the draft had. Answers the refusal, or null.</summary>
    private static string? FieldToSave(JsonObject root, JsonArray fields, (string? Self, string? Slug, string TitleEn) asked, List<JsonObject> publishedFields,
        out JsonObject field, out JsonObject? was, out string? draftType)
    {
        (field, was, draftType) = (new JsonObject(), null, null);
        if (Clean(asked.Self) is not { } own)
        {
            var s = Clean(asked.Slug) ?? Slug.FromName(asked.TitleEn);
            var check = Slug.Check(SlugKinds.Field, s, Slug.SlugsIn(fields).ToList());
            if (!check.Available) return Refusal("field", check, "the fields of the model");
            field["slug"] = s;
            fields.Add(field);
            return null;
        }

        if (BySlug(fields, own) is not { } there) return $"The model has no field '{own}'.";
        (field, was, draftType) = (there, BySlug(publishedFields, own), Str(there["type"]));
        // A field that is not published yet takes the slug that followed its English name; the model's own references to it follow
        var publishedSlugs = publishedFields.Select(f => Str(f["slug"])).OfType<string>().ToList();
        var (old, refused) = Rename(fields, field, SlugKinds.Field, "the fields of the model", asked.Slug, publishedSlugs);
        if (refused is not null) return refused;
        if (old is not null) FollowFieldRename(root, old, Str(field["slug"])!);
        return null;
    }

    private static string? SetSize(JsonObject field, string kind, string? maxLength, string? precision, string? scale)
        => SetInt(field, "maxLength", kind == "text" ? maxLength : null, 1, 4000)
            ?? SetInt(field, "precision", kind == "decimal" ? precision : null, 1, 38)
            ?? SetInt(field, "scale", kind == "decimal" ? scale : null, 0, 38);

    private static string? SetFormula(JsonObject field, string? formula)
    {
        var text = Clean(formula);
        if (text is { Length: > MaxFormula }) return $"A formula is at most {MaxFormula} characters.";
        Keep(field, "formula", text);
        return null;
    }

    /// <summary>Gives a published field of the draft another type and declares what becomes of its values; what only the old type had (size, choices, target,
    /// default, formula) goes with it, and the published type brings it back.</summary>
    internal static string? Retype(JsonObject root, JsonObject published, JsonObject field, JsonObject was, string type, string? target, string? values)
    {
        var draftType = Str(field["type"]);
        if (draftType != type)
        {
            foreach (var name in (string[])["maxLength", "multiline", "precision", "scale", "choices", "target", "default", "formula"])
                if (Str(was["type"]) == type && was[name] is { } before) field[name] = before.DeepClone(); else field.Remove(name);
            field["type"] = type;
        }
        if (type == "lookup")
        {
            if (!ModelTargets.IsTarget(target ?? Str(field["target"]))) return NoTarget;
            if (target is not null) field["target"] = target;
        }
        return ChangeType(root, published, was, field, values, draftType);
    }

    private const string NoTarget = "A lookup names the model it points to as module.model (slugs)." + " | ارجاع، مدل مقصد را به شکل module.model نام می‌برد.";

    /// <summary>Declares what becomes of the values of a published field that is saved with another type or a shorter size; the published type again takes
    /// the declaration back. The question to confirm, or null.</summary>
    private static string? ChangeType(JsonObject root, JsonObject published, JsonObject was, JsonObject field, string? values, string? draftType)
    {
        var slug = Str(field["slug"])!;
        var (before, now) = (Str(was["type"]) ?? "text", Str(field["type"])!);
        if (before == now && (Mapping(published, slug) is not null || !Narrower(was, field)))
        {
            if (Mapping(published, slug) is { } mapping && Mapping(root, slug) is null && (root["adopt"] as JsonObject)?["columns"] is JsonObject columns)
                columns[slug] = mapping.DeepClone();
            if (root["changed"] is not JsonObject changed) return null;
            if ((published["changed"] as JsonObject)?[slug] is { } earlier) changed[slug] = earlier.DeepClone(); else changed.Remove(slug);
            if (changed.Count == 0) root.Remove("changed");
            return null;
        }
        if ((values ?? (draftType == now ? Str(((root["changed"] as JsonObject)?[slug] as JsonObject)?["values"]) : null)) is not { } then)
        {
            var confirm = DefaultTexts.Format("designer.confirmType", slug, before);
            return DefaultTexts.In(confirm, "en") + " | " + DefaultTexts.In(confirm, "fa");
        }
        DeclareChange(root, published, slug, then);
        return null;
    }

    /// <summary>Writes the entry <c>changed</c> of a field: from the old column its published version reads (which leaves <c>adopt.columns</c>), otherwise
    /// from its published type.</summary>
    public static void DeclareChange(JsonObject root, JsonObject published, string slug, string values)
    {
        var type = Str(FieldOf(published, slug)?["type"]) ?? "text";
        var entry = new JsonObject { ["from"] = type };
        if (Mapping(published, slug) is { } column) entry = new JsonObject { ["from"] = column.DeepClone(), ["type"] = type };
        else if ((published["changed"] as JsonObject)?[slug] is JsonObject earlier
            && !(Str(earlier["from"]) is { } word && (Slug.FieldTypes.Contains(word) || word == "reference"))) entry = (JsonObject)earlier.DeepClone();
        entry["values"] = values;
        ((root["adopt"] as JsonObject)?["columns"] as JsonObject)?.Remove(slug);
        if (root["changed"] is not JsonObject changed) root["changed"] = changed = [];
        changed[slug] = entry;
    }

    private static JsonNode? Mapping(JsonObject model, string slug) => ((model["adopt"] as JsonObject)?["columns"] as JsonObject)?[slug];

    /// <summary>Whether a text or a decimal of the same type holds less than before.</summary>
    private static bool Narrower(JsonObject was, JsonObject now)
    {
        static int Number(JsonObject field, string name, int without) => WholeNumber(field[name]) ?? without;
        static int Text(JsonObject field) => Number(field, "maxLength", On(field["multiline"]) ? int.MaxValue : 200);
        static (int Whole, int Scale) Decimal(JsonObject field) => (Number(field, "precision", 18) - Number(field, "scale", 2), Number(field, "scale", 2));
        return Str(now["type"]) switch
        {
            "text" => Text(now) < Text(was),
            "decimal" => Decimal(now).Whole < Decimal(was).Whole || Decimal(now).Scale < Decimal(was).Scale,
            _ => false,
        };
    }

    internal static string ChoiceLines(JsonNode? choices)
        => string.Join("\n", (choices as JsonArray ?? []).OfType<JsonObject>().Where(c => !On(c["retired"])).Select(c =>
        {
            var (en, fa) = Texts(c["title"]);
            return $"{en} | {fa} | {Str(c["slug"])}";
        }));

    /// <summary>The field a field takes its choices from (<c>"choices": "module.model.field"</c>) in its parts; empty for one with choices of its
    /// own.</summary>
    private static (string Module, string Model, string Field) NamedChoices(JsonObject? field)
        => Str(field?["choices"])?.Split('.') is [var module, var model, var named] ? (module, model, named) : ("", "", "");

    private static string ChoicesElsewhere(string field) => field == "used"
        ? T("گزینه‌ها همان واژه‌هایی است که در ردیف‌ها آمده است؛ با ثبت ردیف‌ها تغییر می‌کند.",
            "The choices are the words the rows hold; they change with the rows.")
        : T($"گزینه‌ها از فیلد «{field}» می‌آید؛ همان‌جا تغییرشان دهید.", $"The choices come from the field '{field}': change them there.");

    /// <summary>Why the type of a field cannot be changed; null when it can.</summary>
    private async Task<string?> FixedReasonAsync(string reference, string pointer, string? culture)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return null;
        var part = ReadOnlyPlaces.Of(served, await ServedDefinitions.CurrentAsync(definitions, served)).At(pointer);
        return part?.Reason(culture is null ? null : DefinitionChanges.IsPersian(culture));
    }

    /// <summary>Puts the choices of the lines in their order: a line with the slug of a choice is that choice; one that is left out goes, or is retired
    /// once it is published.</summary>
    private static string? SetChoices(JsonObject field, string lines, IReadOnlySet<string> published)
    {
        if (Str(field["choices"]) is { } named) return Clean(lines) is null ? null : ChoicesElsewhere(named);
        var before = Items(field, "choices").Select(c => (JsonObject)c.DeepClone()).ToList();
        var choices = new JsonArray();
        foreach (var line in lines.Split('\n', StringSplitOptions.TrimEntries).Where(l => l.Trim('|', ' ').Length > 0))
        {
            var parts = line.Split('|', 3, StringSplitOptions.TrimEntries);
            var (en, fa, slug) = (parts[0], parts.ElementAtOrDefault(1) ?? "", Clean(parts.ElementAtOrDefault(2)));
            if (en.Length == 0 || fa.Length == 0) return "A choice has its name in English and in Persian.";
            var choice = slug is null ? null : BySlug(before, slug);
            if (choice is not null) before.Remove(choice);
            else
            {
                var check = Slug.Check(SlugKinds.Choice, slug ?? Slug.FromName(en),
                    Slug.SlugsIn(choices).Concat(before.Select(c => Str(c["slug"])).OfType<string>()).ToList());
                if (!check.Available) return Refusal("choice", check, "the choices of the field");
                choice = new JsonObject { ["slug"] = check.Slug };
            }
            choice["title"] = InBoth(en, fa);
            choice.Remove("retired");
            choices.Add(choice);
        }
        foreach (var left in before.Where(c => Str(c["slug"]) is { } s && published.Contains(s)))
        {
            left["retired"] = true;
            choices.Add(left);
        }
        Keep(field, "choices", choices.Count > 0 ? choices : null);
        return null;
    }

    private static JsonObject? FieldOf(JsonObject root, string? slug) => BySlug(Items(root, "fields"), slug);

    private static bool IsNumber(JsonObject? field) => Str(field?["type"]) is "number" or "decimal";

    public async Task<(bool Success, string? Error)> SaveModelChoiceAsync(string reference, string item, string? self, string? slug, string titleEn,
        string titleFa, string actor, string? value = null)
    {
        if (Unnamed("A choice", titleEn, titleFa) is { } unnamed) return (false, unnamed);
        var parent = Clean(item);
        if (parent is null) return (false, "A choice belongs to a field.");
        return await EditAsync(reference, actor, $"Designer: choice of {parent}", (root, published) =>
        {
            var field = FieldOf(root, parent);
            if (field is null) return $"The model has no field '{parent}'.";
            if (Str(field["choices"]) is { } named) return ChoicesElsewhere(named);
            if (field["choices"] is not JsonArray choices) field["choices"] = choices = [];
            var publishedChoices = Slug.SlugsIn((published is null ? null : FieldOf(published, parent))?["choices"]);
            return SaveNamed(choices, SlugKinds.Choice, "the choices of the field", self, slug, titleEn, titleFa, choice =>
            {
                if (!IsNumber(field)) return null;
                if (!decimal.TryParse(Clean(value), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                    return "A choice of a number field needs the number a record keeps.";
                var kept = number.ToString("G29", CultureInfo.InvariantCulture);
                if (publishedChoices.Contains(Str(choice["slug"])!) && Str(choice["value"]) != kept)
                    return "The number of a published choice is fixed, because records keep it. Add another choice.";
                choice["value"] = kept;
                return null;
            }, publishedChoices);
        });
    }

    /// <summary>The default of a field in its type: a number for number and decimal, true or false for bool, a text otherwise; empty removes it.</summary>
    private static string? SetDefault(JsonObject field, string type, string? text)
    {
        var value = Clean(text);
        if (value is null) { field.Remove("default"); return null; }
        // A default the engine works out (the next number) stays as it is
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
}
