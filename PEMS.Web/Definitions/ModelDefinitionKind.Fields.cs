using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The checks of one field of a model: its type, its target, its value, its formula and its choices.</summary>
public sealed partial class ModelDefinitionKind
{
    /// <summary>One field: its name and texts, what it points to and how it is shown, then the values it takes. A slug that is taken goes into
    /// <paramref name="slugs"/>, a long text into <paramref name="unindexable"/>.</summary>
    private static void ValidateField(JsonObject root, JsonArray fields, int i, HashSet<string> slugs, HashSet<string> unindexable,
        List<DefinitionFieldError> errors)
    {
        var at = $"/fields/{i}";
        if (fields[i] is not JsonObject f) { errors.WrongType(at, "A field is an object."); return; }
        KindChecks.UnknownProperties(f, at, FieldProperties, errors);
        var slug = Str(f["slug"]);
        if (!Slug.IsValid(slug)) errors.Add(new(at + "/slug", "slug", "Def_Err_Type", SlugRule));
        else if (Slug.IsReserved(SlugKinds.Field, slug!))
            errors.Add(new(at + "/slug", "reserved", "Def_Err_Type", $"'{slug}' is a system column of every table."));
        else if (!slugs.Add(slug!)) errors.Duplicate(at + "/slug", $"Two fields have the slug '{slug}'.", "Def_Err_Type");
        var type = Str(f["type"]);
        if (type is null || !Types.Contains(type))
            errors.Add(new(at + "/type", "unknown-type", "Def_Err_Type", "type is one of " + string.Join(", ", Types.Order(StringComparer.Ordinal)) + "."));
        if (!KindChecks.IsText(f["title"])) errors.Required(at + "/title", "title is a text in fa and en.");
        errors.Expect(f["help"], KindChecks.IsText, at + "/help", "help is a text in fa and en.");
        errors.Expect(f["shortTitle"], KindChecks.IsText, at + "/shortTitle", "shortTitle is a text in fa and en: the header of the field's list column.");
        var maxLength = WholeNumber(f["maxLength"]);
        if (f["maxLength"] is not null && maxLength is not (>= 1 and <= 4000))
            errors.Add(new(at + "/maxLength", "range", "Def_Err_Type", "maxLength is a whole number from 1 to 4000."));
        var precision = WholeNumber(f["precision"]) ?? 18;
        var scale = WholeNumber(f["scale"]) ?? 2;
        if (precision is < 1 or > 38 || scale < 0 || scale > precision)
            errors.Add(new(at + "/precision", "range", "Def_Err_Type", "precision is 1 to 38 and scale 0 to precision."));
        ValidateTarget(f, type, slug, at, fields, errors);
        ValidateValue(f, type, at, fields, errors);
        if (type == "text" && maxLength is null && On(f["multiline"]) && slug is not null) unindexable.Add(slug);
        ValidateChoices(root, f, type, slug, at, errors);
    }

    /// <summary>What a field points to and how it is shown: the target of a lookup or a reference, a tree, the format of a text, the label of the target and
    /// the Persian twin.</summary>
    private static void ValidateTarget(JsonObject f, string? type, string? slug, string at, JsonArray fields, List<DefinitionFieldError> errors)
    {
        var toModel = type == "lookup";
        if (toModel && !IsModelName(f["target"]))
            errors.Required(at + "/target",
                Both("A lookup names the model it points to as module.model (slugs).", "فیلد ارجاعی مدل مقصد را به شکل module.model نام می‌برد."));
        // the formats of stream E's components: profile and maxFileMb on a file (RecordFiles), format html and images on a text (RecordHtml), rank on a decimal
        // (after the loop)
        errors.AddRange(RecordFiles.Check(f, at));
        ModelLabelWith.Validate(f, at, errors);
        ModelReferences.Validate(f, at, errors);   // a reference's targets
        errors.Expect(f["format"], format => type == "text" && RecordHtml.IsHtml(Str(format)), at + "/format",
            Both("format is html, on a text field.", "format مقدار html است، روی فیلد متنی."));
        errors.Expect(f["images"], images => IsYesNo(images) && RecordHtml.IsHtml(Str(f["format"])), at + "/images",
            Both("images is true or false, on a field of format html.", "images مقدار true یا false است، روی فیلد با format html."));
        errors.Expect(f[ConvertedKeys.FormerOptions], former => f["choices"] is not null
            && RecordSql.TypeKey.IsMatch(Str(former) ?? ""), $"{at}/{ConvertedKeys.FormerOptions}",
            Both("formerOptions is the key of the choice list the choices of this field replaced.",
                "formerOptions کلید فهرستی است که گزینه‌های این فیلد جای آن را گرفته‌اند."));
        errors.Expect(f["rank"], _ => type == "decimal", at + "/rank",
            Both("rank belongs to a decimal field.", "rank متعلق به فیلد اعشاری است."));
        // tree (a bool on a lookup; the start check holds it to the model itself) and its maxDepth (2 to 50, with tree only)
        errors.Expect(f["tree"], tree => toModel && IsYesNo(tree), at + "/tree",
            Both("tree is true or false, on a lookup of the model to itself.", "tree مقدار true یا false است، روی فیلد ارجاعیِ مدل به خودش."));
        if (f["maxDepth"] is { } maxDepth && !(On(f["tree"]) && WholeNumber(maxDepth) is >= RecordTrees.MinDepth and <= RecordTrees.MaxDepth))
            errors.Add(new(at + "/maxDepth", "out-of-range", "Def_Err_Range",
                Both($"maxDepth is a whole number from {RecordTrees.MinDepth} to {RecordTrees.MaxDepth}, with tree.",
                $"maxDepth عددی صحیح از {RecordTrees.MinDepth} تا {RecordTrees.MaxDepth} است، همراه tree.")));
        // requireActive, a bool on a lookup to a model (the target row must exist and be active when the value is set or changed)
        errors.Expect(f["requireActive"], active => toModel && IsYesNo(active), at + "/requireActive",
            Both("requireActive is true or false, on a lookup to a model.", "requireActive مقدار true یا false است، روی فیلد ارجاعی به یک مدل."));
        errors.Expect(f["mustExist"], rule => toModel && IsMustExist(rule), at + "/mustExist",
            Both("mustExist is { where, message } on a lookup: the row must exist (and hold the where values) when the value is set or changed; message is the "
                + "refusal in fa and en.", "mustExist به شکل { where, message } روی فیلد ارجاعی است: ردیف باید وجود داشته باشد (و مقادیر where را داشته باشد)؛ "
                + "message متن رد به فارسی و انگلیسی است."));
        errors.Expect(f["targetLabel"], label => toModel && RecordLookups.IsLabel(Str(label)), at + "/targetLabel",
            Both("targetLabel is a field of the model a lookup points to, or a template of its fields such as \"{first-name} {last-name}\".",
                "targetLabel فیلدی از مدلی است که فیلد ارجاعی به آن اشاره می‌کند، یا الگویی از فیلدهای آن مانند \"{first-name} {last-name}\"."));
        // the Persian twin of a text field: another text field of the model, shown to a Persian reader when it is not empty
        errors.Expect(f["twin"], twin => type == "text" && Str(twin) != slug && IsSlug(twin)
            && Named(fields, Str(twin), IsTextWithoutTwin) is not null, at + "/twin",
            Both("twin is the slug of another text field of the model (one that names no twin itself), on a text field: a Persian reader sees it when it is "
                + "not empty.", "twin نامک فیلد متنی دیگری از همین مدل است (که خودش twin ندارد)، روی فیلد متنی: خواننده فارسی‌زبان آن را می‌بیند اگر خالی "
                + "نباشد."));
    }

    /// <summary>The first field of the model with this slug that also <paramref name="fits"/>; null when there is none.</summary>
    private static JsonObject? Named(JsonArray fields, string? slug, Func<JsonObject, bool>? fits = null)
        => fields.OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == slug && fits?.Invoke(f) != false);

    private static bool IsTextWithoutTwin(JsonObject field) => Str(field["type"]) == "text" && field["twin"] is null;

    /// <summary><c>mustExist</c>, on a lookup: <c>{ "where": { "is-active": true }, "message": { "fa", "en" } }</c> (RecordWrites.MissingAsync).</summary>
    private static bool IsMustExist(JsonNode node)
    {
        if (node is not JsonObject rule || CatalogInputs.Of("model.field.mustExist").Unknown(rule).Any() || !KindChecks.IsText(rule["message"])) return false;
        return rule["where"] is not { } where || where is JsonObject { Count: > 0 } values && values.All(v => RecordSql.IsName(v.Key) && v.Value is JsonValue);
    }

    /// <summary>The values a field takes: normalized, numbered, worked out by a formula or summed up, and the roles that read or write it.</summary>
    private static void ValidateValue(JsonObject f, string? type, string at, JsonArray fields, List<DefinitionFieldError> errors)
    {
        // P16 normalize and sanitize, P13 clampInsteadOfRefuse and default.next, P15 codec
        FieldNormalize.Validate(f, type, at, fields, errors);
        RecordNumberScheme.Validate(f, type, at, fields, errors);   // numberingScheme
        FieldCodecs.Validate(f, type, at, errors);
        // a computed field's formula, and the roles that may read or write the field (the model owns them, design §3.1a)
        var formula = Str(f["formula"]);
        if (f["formula"] is not null && formula is not { Length: > 0 and <= 2000 })
            errors.WrongType(at + "/formula", "formula is a text of at most 2000 characters.");
        else if (formula is not null) ValidateFormula(f, formula, type, at, errors);
        // the settings a formula reads, the newest active row of a record type or a model (as a record type's computed field)
        if (f["settings"] is { } settings)
        {
            if (f["formula"] is null) errors.WrongType(at + "/settings", "settings is for a field with a formula.");
            ComputedSettings.Check(settings, at + "/settings", fields.OfType<JsonObject>().Select(x => Str(x["slug"])), errors);
        }
        foreach (var access in new[] { "read", "write" }) errors.Expect(f[access], IsRoleNames, at + "/" + access, access + " is a list of role names.");
        if (type is not null) RecordRollups.Validate(f, type, at, errors);   // a total of child rows, as a record type's rollup field
        // a field that is unique among the rows (true or false), and a numbered text field (not with a formula), as a record type's
        RecordTypeKind.ValidateUniqueField(f, at, errors);
        RecordTypeKind.ValidateNumbering(f, type, at, "formula", errors, tokens: true);   // a model's pattern may hold lookup tokens
    }

    private static bool IsRoleNames(JsonNode node) => node is JsonArray { Count: > 0 } roles && roles.All(r => Str(r) is { Length: > 0 and <= 256 });

    /// <summary>The engine works the formula out on every write (root values: the row; a slug with a dash is read as values['due-date']), so it compiles and
    /// fits a field it can fill.</summary>
    private static void ValidateFormula(JsonObject f, string formula, string? type, string at, List<DefinitionFieldError> errors)
    {
        if (type is not null && !CanCompute(type))
            errors.WrongType(at + "/formula", "A formula is for a text, number, decimal, date, datetime, bool or choice field.");
        else if (!PEMS.Application.Expressions.ExpressionCompiler.TryCompile(formula, out _, out var problem, FormulaRoots))
            errors.Add(new(at + "/formula", "invalid-expression", "Def_Err_Expression", "formula does not compile: " + problem!.Message));
        if (f["default"] is not null)
            errors.Add(new(at + "/default", "overlap", "Def_Err_Type", "A field with a formula is worked out by the engine, so it has no default."));
        if (ComputedSettings.Asked(formula) && f["settings"] is null)
            errors.Required(at + "/settings", "The formula reads settings, so it names the settings record type or model (settings).");
    }

    /// <summary>The choices of a field (of a text field offered, not enforced; Of a number too), or the value list it takes them from.</summary>
    private static void ValidateChoices(JsonObject root, JsonObject f, string? type, string? slug, string at, List<DefinitionFieldError> errors)
    {
        // a choice field may take its choices from a value list whose rows an administrator edits, as a record type's
        errors.Expect(f["list"], list => type == "choice" && f["choices"] is null && Str(list) is { Length: > 0 and <= 80 }, at + "/list",
            Both("list is the key of a value list, for a choice field without its own choices.",
                "list کلید یک فهرست مقدار است، برای فیلد انتخابی بدون گزینه‌های خودش."));
        if (f["choices"] is not { } node) return;
        // the choices of a text field are offered, not enforced
        // and those of a number (a level from 1 to 5), each with the number the row holds as its value
        if (type is not (null or "choice" or "text" or "number" or "decimal"))
            errors.WrongType(at + "/choices", Both("choices is for a choice, a text or a number field.", "choices برای فیلد انتخابی، متنی یا عددی است."));
        // the choices of another field (BorrowedModelParts)
        if (Str(node) is { } named && RecordSql.IsModel(named[..Math.Max(named.LastIndexOf('.'), 0)])) return;
        if (node is not JsonArray choices) { errors.WrongType(at + "/choices", "choices is a list."); return; }
        var mapped = (((root["adopt"] as JsonObject)?["columns"] as JsonObject)?[slug ?? ""] as JsonObject)?["values"] is not null;
        var (slugs, values) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (var (choice, here) in errors.EachObject(choices, $"{at}/choices", "A choice is an object."))
        {
            KindChecks.UnknownProperties(choice, here, ChoiceProperties, errors);
            var own = Str(choice["slug"]);
            if (!Slug.IsValid(own)) errors.Add(new(here + "/slug", "slug", "Def_Err_Type", SlugRule));
            else if (!slugs.Add(own!)) errors.Duplicate(here + "/slug", $"Two choices have the slug '{own}'.", "Def_Err_Type");
            ValidateChoiceValue(choice["value"], own, type, mapped, values, here + "/value", errors);
            if (!KindChecks.IsText(choice["title"])) errors.Required(here + "/title", "title is a text in fa and en.");
        }
    }

    /// <summary>The word an old table keeps for a choice, one per choice; not beside the map of an adopted column (<paramref name="mapped"/>), which keeps the
    /// slug in the model.</summary>
    private static void ValidateChoiceValue(JsonNode? node, string? slug, string? type, bool mapped, HashSet<string> taken, string at,
        List<DefinitionFieldError> errors)
    {
        var word = Str(node);
        if (node is not null && (word is not { Length: <= 100 } || mapped))
            errors.WrongType(at, Both("value is the text the table keeps, at most 100 characters, on a field without a map of values.",
                "value متنی است که جدول نگه می‌دارد، حداکثر ۱۰۰ نویسه، روی فیلدی بدون نگاشت values."));
        else if (type is "number" or "decimal" && !decimal.TryParse(word, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            errors.WrongType(at, Both("A choice of a number field has the number as its value.", "گزینهٔ یک فیلد عددی، عدد را در value دارد."));
        else if ((word ?? slug) is { } kept && !taken.Add(kept))
            errors.Duplicate(at, Both($"Two choices hold '{kept}'.", $"دو گزینه مقدار '{kept}' دارند."), "Def_Err_Type");
    }
}
