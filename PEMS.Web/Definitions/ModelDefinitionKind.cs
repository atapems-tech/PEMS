using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1252 (W1-A of SCRUM-1250, design §3.1, §3.4d): a model, one of the four definition kinds. Key <c>module.model</c> (slugs); its table is always <c>[module].[model]</c>, made by
/// <see cref="ModelSchemaApplier"/>. Payload: <c>fields</c> (each with <c>slug</c>, <c>type</c>, <c>title</c> in fa and en, and its size), <c>indexes</c>, <c>titleField</c>, <c>workflow</c>.
/// The model owns every fact about the data; a screen only arranges it. SCRUM-1259: a field may also carry <c>formula</c> (a computed field) and <c>read</c> and <c>write</c> (the roles that may read or
/// write it), edited by the model designer. SCRUM-1270: a field's <c>shortTitle</c> (fa and en, the header of its list column; the title otherwise), <c>rowAccess</c> (the rows each role sees, as a record type's) and <c>legacy</c> (the record type it was converted from, <see cref="ModelLegacy"/>).
/// SCRUM-1284: a field's <c>unique</c> and <c>numbering</c>, and the model's <c>unique</c> rules over several fields, checked and read as a record type's.
/// SCRUM-1302 (E1-A9 part a): a lookup may point to a platform entity, <c>"target": "entity:Name"</c>, with <c>targetLabel</c>, the entity property that labels it.
/// SCRUM-1302 (E1-A8): a lookup's <c>filter</c>, <c>{ "&lt;target-field&gt;": "&lt;own-field&gt;" }</c> (1 to 3): the looked-up row must match the record's own fields (a cascading lookup).
/// </summary>
public sealed class ModelDefinitionKind(EntityCatalog? catalog = null) : IDefinitionKind
{
    /// <summary>SCRUM-1302 (A7): the catalog an <c>adopt</c> names its entity from (the platform's own when none is given).</summary>
    private static readonly Lazy<EntityCatalog> PlatformCatalog = new(EntityCatalog.Default);

    public const string Kind = SlugKinds.Model;

    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "text", "number", "decimal", "date", "datetime", "bool", "user", "file", "choice", "status", "lookup", "reference" };

    private static readonly CatalogInputs Properties = CatalogInputs.Of("model");   // SCRUM-1250 (E6, E6c, T3, E7, wave 3 link and palette)
    private static readonly CatalogInputs FieldProperties = CatalogInputs.Of("model.field");   // SCRUM-1250 (E6b): labelWith; (wave 2, P6): twin
    private static readonly CatalogInputs ChoiceProperties = CatalogInputs.Of("model.field.choice");
    private static readonly CatalogInputs IndexProperties = CatalogInputs.Of("model.index");

    private const string SlugRule = "slug is lowercase letters, digits and single dashes, a letter first, at most 60 characters.";

    public string Key => Kind;

    /// <summary>SCRUM-1263: the roots a formula reads (the computed fields of the record engine, <see cref="RecordComputed"/>).</summary>
    public static IReadOnlyCollection<string> FormulaRoots => RecordComputed.Roots;

    /// <summary>SCRUM-1263: a field type a formula can fill (not a lookup, user, file or status: those name rows, people, files and workflow states).</summary>
    public static bool CanCompute(string type) => type is not ("lookup" or "user" or "file" or "status");

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A model is an object.")];
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Properties, errors);
        if (root["fields"] is not JsonArray fields) { errors.Required("/fields", "fields is the list of the model's fields."); return errors; }

        var slugs = new HashSet<string>(StringComparer.Ordinal);
        var unindexable = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < fields.Count; i++) ValidateField(root, fields, i, slugs, unindexable, errors);
        ValidateReferences(fields, slugs, errors);
        ValidateSections(root, fields, slugs, errors);
        ValidateIndexes(root, slugs, unindexable, errors);
        return errors;
    }

    /// <summary>One field: its name and texts, what it points to and how it is shown, then the values it takes. A slug that is taken goes into <paramref name="slugs"/>, a long text into <paramref name="unindexable"/>.</summary>
    private static void ValidateField(JsonObject root, JsonArray fields, int i, HashSet<string> slugs, HashSet<string> unindexable, List<DefinitionFieldError> errors)
    {
        var at = $"/fields/{i}";
        if (fields[i] is not JsonObject f) { errors.WrongType(at, "A field is an object."); return; }
        KindChecks.UnknownProperties(f, at, FieldProperties, errors);
        var slug = Str(f["slug"]);
        if (!Slug.IsValid(slug)) errors.Add(new(at + "/slug", "slug", "Def_Err_Type", SlugRule));
        else if (Slug.IsReserved(SlugKinds.Field, slug!)) errors.Add(new(at + "/slug", "reserved", "Def_Err_Type", $"'{slug}' is a system column of every table."));
        else if (!slugs.Add(slug!)) errors.Add(new(at + "/slug", "duplicate", "Def_Err_Type", $"Two fields have the slug '{slug}'."));
        var type = Str(f["type"]);
        if (type is null || !Types.Contains(type))
            errors.Add(new(at + "/type", "unknown-type", "Def_Err_Type", "type is one of " + string.Join(", ", Types.Order(StringComparer.Ordinal)) + "."));
        if (!KindChecks.IsText(f["title"])) errors.Required(at + "/title", "title is a text in fa and en.");
        errors.Expect(f["help"], KindChecks.IsText, at + "/help", "help is a text in fa and en.");
        errors.Expect(f["shortTitle"], KindChecks.IsText, at + "/shortTitle", "shortTitle is a text in fa and en: the header of the field's list column.");   // SCRUM-1270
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

    /// <summary>What a field points to and how it is shown: the target of a lookup or a reference, a tree, the format of a text, the label of a platform entity and the Persian twin.</summary>
    private static void ValidateTarget(JsonObject f, string? type, string? slug, string at, JsonArray fields, List<DefinitionFieldError> errors)
    {
        // SCRUM-1302 (E1-A9 part a): or a platform entity of the catalog, entity:{Name}, labelled by one of its readable properties (targetLabel); the catalog is checked at start
        var toEntity = type == "lookup" && RecordEntityLookups.EntityTarget.IsMatch(Str(f["target"]) ?? "");
        var toModel = type == "lookup" && !toEntity;
        if (toModel && !Slug.TryParseKey(SlugKinds.Model, Str(f["target"]), out _, out _, out _))
            errors.Required(at + "/target", Both("A lookup names the model it points to as module.model (slugs), or a platform entity as entity:{Name}.", "فیلد ارجاعی مدل مقصد را به شکل module.model، یا موجودیت سامانه را به شکل entity:{Name} نام می‌برد."));
        // SCRUM-1302 (A13): the formats of stream E's components: profile and maxFileMb on a file (RecordFiles), format html and images on a text (RecordHtml), rank on a decimal (after the loop)
        errors.AddRange(RecordFiles.Check(f, at));
        ModelLabelWith.Validate(f, at, errors);   // SCRUM-1250 (E6b)
        ModelReferences.Validate(f, at, errors);   // SCRUM-1302 (A8): a reference's targets
        errors.Expect(f["format"], format => type == "text" && RecordHtml.IsHtml(Str(format)), at + "/format",
            Both("format is html, on a text field.", "format مقدار html است، روی فیلد متنی."));
        errors.Expect(f["images"], images => IsYesNo(images) && RecordHtml.IsHtml(Str(f["format"])), at + "/images",
            Both("images is true or false, on a field of format html.", "images مقدار true یا false است، روی فیلد با format html."));
        errors.Expect(f[ConvertedKeys.FormerOptions], former => f["choices"] is not null && RecordSql.TypeKey.IsMatch(Str(former) ?? ""), $"{at}/{ConvertedKeys.FormerOptions}",
            Both("formerOptions is the key of the choice list the choices of this field replaced.", "formerOptions کلید فهرستی است که گزینه‌های این فیلد جای آن را گرفته‌اند."));
        errors.Expect(f["rank"], _ => type == "decimal", at + "/rank",
            Both("rank belongs to a decimal field.", "rank متعلق به فیلد اعشاری است."));
        // SCRUM-1302 (E1-A7, A11): tree (a bool on a lookup; the start check holds it to the model itself) and its maxDepth (2 to 50, with tree only)
        errors.Expect(f["tree"], tree => toModel && IsYesNo(tree), at + "/tree",
            Both("tree is true or false, on a lookup of the model to itself.", "tree مقدار true یا false است، روی فیلد ارجاعیِ مدل به خودش."));
        if (f["maxDepth"] is { } maxDepth && !(On(f["tree"]) && WholeNumber(maxDepth) is >= RecordTrees.MinDepth and <= RecordTrees.MaxDepth))
            errors.Add(new(at + "/maxDepth", "out-of-range", "Def_Err_Range", Both($"maxDepth is a whole number from {RecordTrees.MinDepth} to {RecordTrees.MaxDepth}, with tree.", $"maxDepth عددی صحیح از {RecordTrees.MinDepth} تا {RecordTrees.MaxDepth} است، همراه tree.")));
        // SCRUM-1302 (E1-A1): requireActive, a bool on a lookup to a model (the target row must exist and be active when the value is set or changed)
        errors.Expect(f["requireActive"], active => toModel && IsYesNo(active), at + "/requireActive",
            Both("requireActive is true or false, on a lookup to a model.", "requireActive مقدار true یا false است، روی فیلد ارجاعی به یک مدل."));
        errors.Expect(f["mustExist"], rule => toEntity && IsMustExist(rule), at + "/mustExist",
            Both("mustExist is { where, message } on a lookup to an entity: the row must exist (and hold the where values) when the value is set or changed; message is the refusal in fa and en.", "mustExist به شکل { where, message } روی فیلد ارجاعی به یک موجودیت است: ردیف باید وجود داشته باشد (و مقادیر where را داشته باشد)؛ message متن رد به فارسی و انگلیسی است."));
        // SCRUM-1302 (A8): or a reference with an entity target
        var labelled = toEntity || ModelReferences.TargetsOf(f)?.Any(t => RecordEntityLookups.EntityName(t) is not null) == true;
        if (toEntity && f["targetLabel"] is null)
            errors.Required(at + "/targetLabel", Both("A lookup to a platform entity names the property that labels it (targetLabel).", "ارجاع به موجودیت سامانه ویژگی برچسب آن را نام می‌برد (targetLabel)."));
        errors.Expect(f["targetLabel"], label => labelled && IsTargetLabel(Str(label), type), at + "/targetLabel",
            Both("targetLabel is a property name of the platform entity a lookup points to (entity:{Name}), or a template of property names such as \"{FirstName} {LastName}\".", "targetLabel نام ویژگی موجودیت سامانه‌ای است که فیلد ارجاعی به آن اشاره می‌کند، یا الگویی از نام ویژگی‌ها مانند \"{FirstName} {LastName}\"."));
        // SCRUM-1250 (wave 2, P6): the Persian twin of a text field: another text field of the model, shown to a Persian reader when it is not empty
        errors.Expect(f["twin"], twin => type == "text" && Str(twin) != slug && Slug.IsValid(Str(twin)) && Named(fields, Str(twin), IsTextWithoutTwin) is not null, at + "/twin",
            Both("twin is the slug of another text field of the model (one that names no twin itself), on a text field: a Persian reader sees it when it is not empty.", "twin نامک فیلد متنی دیگری از همین مدل است (که خودش twin ندارد)، روی فیلد متنی: خواننده فارسی‌زبان آن را می‌بیند اگر خالی نباشد."));
    }

    /// <summary>The first field of the model with this slug that also <paramref name="fits"/>; null when there is none.</summary>
    private static JsonObject? Named(JsonArray fields, string? slug, Func<JsonObject, bool>? fits = null)
        => fields.OfType<JsonObject>().FirstOrDefault(f => Str(f["slug"]) == slug && fits?.Invoke(f) != false);

    private static bool IsTextWithoutTwin(JsonObject field) => Str(field["type"]) == "text" && field["twin"] is null;

    /// <summary>SCRUM-1250 (wave 2): <c>mustExist</c>, on a lookup to an entity: <c>{ "where": { "IsActive": true }, "message": { "fa", "en" } }</c> (RecordWrites.EntityLookupProblemAsync).</summary>
    private static bool IsMustExist(JsonNode node)
    {
        if (node is not JsonObject rule || CatalogInputs.Of("model.field.mustExist").Unknown(rule).Any() || !KindChecks.IsText(rule["message"])) return false;
        return rule["where"] is not { } where || where is JsonObject { Count: > 0 } values && values.All(v => IsPropertyName(v.Key) && v.Value is JsonValue);
    }

    /// <summary>A property name of the platform entity or, SCRUM-1250 (wave 2, P6), on a lookup a template of property names (<c>{FirstName} {LastName}</c>).</summary>
    private static bool IsTargetLabel(string? label, string? type)
    {
        if (RecordLookups.Label.IsMatch(label ?? "")) return true;
        return type == "lookup" && EntityLabel.IsTemplate(label) && RecordLookups.IsLabel(label)
            && RecordLookups.Names(label!).All(n => RecordLookups.Label.IsMatch(n) || RecordLookups.IsPath(n));
    }

    /// <summary>The values a field takes: normalized, numbered, worked out by a formula or summed up, and the roles that read or write it.</summary>
    private static void ValidateValue(JsonObject f, string? type, string at, JsonArray fields, List<DefinitionFieldError> errors)
    {
        // SCRUM-1250 (wave 2, batch B): P16 normalize and sanitize, P13 clampInsteadOfRefuse and default.next, P15 codec
        FieldNormalize.Validate(f, type, at, fields, errors);
        RecordNumberScheme.Validate(f, type, at, fields, errors);   // SCRUM-1250 (ERP round 1): numberingScheme
        FieldCodecs.Validate(f, type, at, errors);
        // SCRUM-1259 (W2-B): a computed field's formula, and the roles that may read or write the field (the model owns them, design §3.1a)
        var formula = Str(f["formula"]);
        if (f["formula"] is not null && formula is not { Length: > 0 and <= 2000 }) errors.WrongType(at + "/formula", "formula is a text of at most 2000 characters.");
        else if (formula is not null) ValidateFormula(f, formula, type, at, errors);
        // SCRUM-1263: the settings a formula reads, the newest active row of a record type or a model (as a record type's computed field, SCRUM-1027)
        if (f["settings"] is { } settings)
        {
            if (f["formula"] is null) errors.WrongType(at + "/settings", "settings is for a field with a formula.");
            ComputedSettings.Check(settings, at + "/settings", fields.OfType<JsonObject>().Select(x => Str(x["slug"])), errors);
        }
        foreach (var access in new[] { "read", "write" }) errors.Expect(f[access], IsRoleNames, at + "/" + access, access + " is a list of role names.");
        if (type is not null) RecordRollups.Validate(f, type, at, errors);   // SCRUM-1260: a total of child rows, as a record type's rollup field
        // SCRUM-1284: a field that is unique among the rows (true or false), and a numbered text field (not with a formula), as a record type's
        RecordTypeKind.ValidateUniqueField(f, at, errors);
        RecordTypeKind.ValidateNumbering(f, type, at, "formula", errors, tokens: true);   // SCRUM-1302 (A9): a model's pattern may hold lookup tokens
    }

    private static bool IsRoleNames(JsonNode node) => node is JsonArray { Count: > 0 } roles && roles.All(r => Str(r) is { Length: > 0 and <= 256 });

    /// <summary>SCRUM-1263: the engine works the formula out on every write (root values: the row; a slug with a dash is read as values['due-date']), so it compiles and fits a field it can fill.</summary>
    private static void ValidateFormula(JsonObject f, string formula, string? type, string at, List<DefinitionFieldError> errors)
    {
        if (type is not null && !CanCompute(type)) errors.WrongType(at + "/formula", "A formula is for a text, number, decimal, date, datetime, bool or choice field.");
        else if (!PEMS.Application.Expressions.ExpressionCompiler.TryCompile(formula, out _, out var problem, FormulaRoots))
            errors.Add(new(at + "/formula", "invalid-expression", "Def_Err_Expression", "formula does not compile: " + problem!.Message));
        if (f["default"] is not null) errors.Add(new(at + "/default", "overlap", "Def_Err_Type", "A field with a formula is worked out by the engine, so it has no default."));
        if (ComputedSettings.Asked(formula) && f["settings"] is null)
            errors.Required(at + "/settings", "The formula reads settings, so it names the settings record type or model (settings).");
    }

    /// <summary>What names other fields of the model, a later one too: the filter of a lookup, the tokens of a number and a rank.</summary>
    private static void ValidateReferences(JsonArray fields, HashSet<string> slugs, List<DefinitionFieldError> errors)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i] is not JsonObject f) continue;
            // SCRUM-1302 (E1-A8): a lookup's filter names own fields of the model, any of them (a later field too)
            if (f["filter"] is { } filter) ValidateFilter(f, filter, $"/fields/{i}/filter", slugs, errors);
            if (Str(f["numbering"]) is { } pattern) ValidateNumberTokens(pattern, fields, $"/fields/{i}/numbering", errors);
            if (Str(f["type"]) == "decimal") RecordRanks.Validate(f["rank"], slugs.Append("is-active").ToList(), $"/fields/{i}/rank", errors);   // SCRUM-1302 (A13)
        }
    }

    /// <summary>
    /// SCRUM-1302 (A9): a numbering token {field:x.y} starts with a lookup x of the model (its target's field y is read at the save).
    /// SCRUM-1250 (wave 2, P11): a composed pattern reads own fields and, through any lookup, the fields of a model or the properties of a platform entity.
    /// </summary>
    private static void ValidateNumberTokens(string pattern, JsonArray fields, string at, List<DefinitionFieldError> errors)
    {
        if (RecordNumbers.IsComposed(pattern))
        {
            if (RecordNumbers.Problem(pattern, slug => Str(Named(fields, slug)?["type"]), withId: false) is { } problem) errors.UnknownField(at, problem);
            return;
        }
        foreach (var path in RecordNumbering.Tokens(pattern))
        {
            var parts = path.Split('.');
            var lookup = Named(fields, parts[0]);
            var toEntity = RecordEntityLookups.EntityName(Str(lookup?["target"])) is not null;
            if (Str(lookup?["type"]) != "lookup" || toEntity && parts[1] != RecordNumbering.IdToken)   // SCRUM-1250 (E10): {field:x.id} on any lookup
                errors.UnknownField(at, Both($"The token {{field:{path}}} starts with a lookup of the model to a model ({{field:x.id}}: any lookup).", $"توکن {{field:{path}}} با فیلد ارجاعیِ مدل به یک مدل آغاز می‌شود."));
        }
    }

    /// <summary>The other sections of the model, each checked by the part of the engine that reads it, against the model's own fields.</summary>
    private void ValidateSections(JsonObject root, JsonArray fields, HashSet<string> slugs, List<DefinitionFieldError> errors)
    {
        var entities = catalog ?? PlatformCatalog.Value;
        // SCRUM-1260: the save rules, the global search and the daily reminders of the model, checked as a record type's against the model's own slugs
        var parsed = ModelRecords.Parse("model", "draft", root);
        RecordRules.Validate(ParameterSettings.WithChoices(root["rules"], parsed.Fields), parsed, errors);
        RecordSearch.Validate(root["search"], parsed, errors);
        RecordReminders.Validate(root["reminders"], parsed, errors);
        RecordFollows.Validate(root["follows"], parsed, entities, errors);   // SCRUM-1130
        ModelPersons.Validate(root, parsed, errors);   // SCRUM-1415
        RecordIndex.Validate(root["index"], parsed, errors);   // SCRUM-1250 (wave 2f)
        // SCRUM-1270: the rows each role sees (as a record type's rowAccess), and the record type the model was converted from (its table moves once, ModelSchemaApplier)
        RecordRowAccess.Validate(root["rowAccess"], parsed, errors);
        RecordGates.Validate(root["gates"], root["conditions"], parsed, errors);   // SCRUM-1250 (wave 2, P19): the named row gates
        RecordPhaseAccess.Validate(root[RecordPhaseAccess.Property], parsed, errors);   // SCRUM-1250 (ERP round 1): what each phase lets a user do with a part of a record
        // SCRUM-1302 (A7): a model may adopt a catalog entity's dbo table
        if (root["adopt"] is not null)
        {
            var named = fields.OfType<JsonObject>().Where(f => Slug.IsValid(Str(f["slug"]))).ToList();
            var targets = BySlug(named.Where(f => ModelReferences.TargetsOf(f) is not null), f => ModelReferences.TargetsOf(f)!);   // SCRUM-1302 (A8): the targets of a reference on two columns
            ModelAdoptions.Validate(root, BySlug(named, f => Str(f["type"])), entities, errors, targets);
        }
        FieldChange.Validate(root, slugs, errors);   // SCRUM-1418
        AdoptedTables.Check(FieldChange.EarlierAdopt(root), entities, RecordWhere.Model, errors);   // SCRUM-1398
        ModelSingletons.Validate(root, errors);   // SCRUM-1302 (A12)
        // SCRUM-1250 (T3): detailPage is a path of this site with {id} where the record id goes (the page My Work, the search and the reminders open for a record)
        if (root["detailPage"] is { } page && !(IsLocalPath(page) && Str(page)!.Contains(ModelAddresses.IdSlot, StringComparison.Ordinal)))
            errors.Add(new("/detailPage", "invalid-redirect", "Def_Err_Redirect", "detailPage is a path of this site with {id} where the record id goes, for example /p/x-details?id={id}."));
        ModelRights.Validate(root, errors);   // SCRUM-1302 (G-CE)
        RecordTypeKind.ValidateListPage(root, errors);
        ModelOpenAccess.Validate(root, errors);   // SCRUM-1250 (E6)
        ModelDerivedOff.Validate(root, errors);   // SCRUM-1250 (E6c)
        RecordFieldGrants.Validate(root, errors);   // SCRUM-1398
        FixedAccess.Validate(root, errors);
        ModelAttachments.Validate(root[ModelAttachments.Property], parsed, errors);   // SCRUM-1250 (E7): the files of a record, a part of the model
        // SCRUM-1250 (wave 3, E6): the page of a record by document type
        ModelLinks.Validate(root[ModelLinks.Property], "/" + ModelLinks.Property, errors);
        ModelLinks.ValidatePalette(root[ModelLinks.PaletteProperty], "/" + ModelLinks.PaletteProperty, errors);
        ModelSystemTables.Validate(root, errors);   // SCRUM-1302 (SCRUM-1292)
        RecordTypeKind.ValidateUnique(root["unique"], parsed, errors);   // SCRUM-1284: the unique rules over several fields (system columns included), as a record type's
        ModelLegacy.Validate(root["legacy"], BySlug(fields.OfType<JsonObject>(), f => Str(f["type"])), errors);
    }

    /// <summary>A value of each field by its slug, the first field when two have the same; a field without a slug is left out.</summary>
    private static Dictionary<string, T> BySlug<T>(IEnumerable<JsonObject> fields, Func<JsonObject, T> value)
        => fields.Where(f => Str(f["slug"]) is not null).GroupBy(f => Str(f["slug"])!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => value(g.First()), StringComparer.Ordinal);

    /// <summary>The title field, the workflow and the indexes.</summary>
    private static void ValidateIndexes(JsonObject root, HashSet<string> slugs, HashSet<string> unindexable, List<DefinitionFieldError> errors)
    {
        var known = slugs.Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);
        if (root["titleField"] is { } title && !IsOneOf(title, known)) errors.UnknownField("/titleField", "titleField is the slug of a field.");
        if (root["workflow"] is { } workflow && !Slug.IsValid(Str(workflow))) errors.Add(new("/workflow", "slug", "Def_Err_Type", "workflow is the slug of the model's workflow."));
        if (root["indexes"] is not { } node) return;
        if (node is not JsonArray indexes) { errors.WrongType("/indexes", "indexes is a list."); return; }
        for (var i = 0; i < indexes.Count; i++)
        {
            var at = $"/indexes/{i}";
            if (indexes[i] is not JsonObject index) { errors.WrongType(at, "An index is an object."); continue; }
            KindChecks.UnknownProperties(index, at, IndexProperties, errors);
            var names = (index["fields"] as JsonArray ?? []).Select(Str).ToList();
            if (names.Count == 0) errors.Required(at + "/fields", "An index names one field or more.");
            foreach (var name in names)
                if (name is null || !known.Contains(name)) errors.UnknownField(at + "/fields", $"'{name}' is not a field of the model.");
                else if (unindexable.Contains(name)) errors.Add(new(at + "/fields", "unindexable", "Def_Err_Type", $"'{name}' is a long text with no maxLength; it cannot be indexed."));
        }
    }

    /// <summary>SCRUM-1302: the most entries of a lookup's <c>filter</c>.</summary>
    public const int MaxFilters = 3;

    /// <summary>The choices of a field (SCRUM-1420: of a text field offered, not enforced; SCRUM-1425: of a number too), or the value list it takes them from.</summary>
    private static void ValidateChoices(JsonObject root, JsonObject f, string? type, string? slug, string at, List<DefinitionFieldError> errors)
    {
        // SCRUM-1425: a choice field may take its choices from a value list whose rows an administrator edits, as a record type's
        errors.Expect(f["list"], list => type == "choice" && f["choices"] is null && Str(list) is { Length: > 0 and <= 80 }, at + "/list",
            Both("list is the key of a value list, for a choice field without its own choices.", "list کلید یک فهرست مقدار است، برای فیلد انتخابی بدون گزینه‌های خودش."));
        if (f["choices"] is not { } node) return;
        // SCRUM-1420: the choices of a text field are offered, not enforced
        // SCRUM-1425: and those of a number (a level from 1 to 5), each with the number the row holds as its value
        if (type is not (null or "choice" or "text" or "number" or "decimal"))
            errors.WrongType(at + "/choices", Both("choices is for a choice, a text or a number field.", "choices برای فیلد انتخابی، متنی یا عددی است."));
        if (node is not JsonArray choices) { errors.WrongType(at + "/choices", "choices is a list."); return; }
        var mapped = (((root["adopt"] as JsonObject)?["columns"] as JsonObject)?[slug ?? ""] as JsonObject)?["values"] is not null;
        var (slugs, values) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        for (var c = 0; c < choices.Count; c++)
        {
            var here = $"{at}/choices/{c}";
            if (choices[c] is not JsonObject choice) { errors.WrongType(here, "A choice is an object."); continue; }
            KindChecks.UnknownProperties(choice, here, ChoiceProperties, errors);
            var own = Str(choice["slug"]);
            if (!Slug.IsValid(own)) errors.Add(new(here + "/slug", "slug", "Def_Err_Type", SlugRule));
            else if (!slugs.Add(own!)) errors.Add(new(here + "/slug", "duplicate", "Def_Err_Type", $"Two choices have the slug '{own}'."));
            ValidateChoiceValue(choice["value"], own, type, mapped, values, here + "/value", errors);
            if (!KindChecks.IsText(choice["title"])) errors.Required(here + "/title", "title is a text in fa and en.");
        }
    }

    /// <summary>SCRUM-1420: the word an old table keeps for a choice, one per choice; not beside the map of an adopted column (<paramref name="mapped"/>), which keeps the slug in the model.</summary>
    private static void ValidateChoiceValue(JsonNode? node, string? slug, string? type, bool mapped, HashSet<string> taken, string at, List<DefinitionFieldError> errors)
    {
        var word = Str(node);
        if (node is not null && (word is not { Length: <= 100 } || mapped))
            errors.WrongType(at, Both("value is the text the table keeps, at most 100 characters, on a field without a map of values.", "value متنی است که جدول نگه می‌دارد، حداکثر ۱۰۰ نویسه، روی فیلدی بدون نگاشت values."));
        else if (type is "number" or "decimal" && !decimal.TryParse(word, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            errors.WrongType(at, Both("A choice of a number field has the number as its value.", "گزینهٔ یک فیلد عددی، عدد را در value دارد."));
        else if ((word ?? slug) is { } kept && !taken.Add(kept))
            errors.Add(new(at, "duplicate", "Def_Err_Type", Both($"Two choices hold '{kept}'.", $"دو گزینه مقدار '{kept}' دارند.")));
    }

    /// <summary>
    /// SCRUM-1302 (E1-A8): a lookup's <c>filter</c> is an object of 1 to <see cref="MaxFilters"/> entries, each a field slug of the target model to a field slug of this model other than the
    /// lookup itself (the target's fields are read at run time: a slug that is not one matches no row).
    /// </summary>
    private static void ValidateFilter(JsonObject field, JsonNode node, string at, IReadOnlySet<string> slugs, List<DefinitionFieldError> errors)
    {
        var toModel = Str(field["type"]) == "lookup" && RecordEntityLookups.EntityName(Str(field["target"])) is null;
        if (!toModel || node is not JsonObject { Count: > 0 } filter)
        {
            errors.WrongType(at, Both("filter is for a lookup field to a model: { target field: own field }, 1 to 3 entries.", "filter برای فیلد ارجاعی به یک مدل است: { فیلد مقصد: فیلد خود }، 1 تا 3 مورد."));
            return;
        }
        if (filter.Count > MaxFilters) errors.Add(new(at, "too-many", "Def_Err_Range", Both($"A filter has at most {MaxFilters} entries.", $"filter حداکثر {MaxFilters} مورد دارد.")));
        var own = Str(field["slug"]);
        foreach (var (targetField, value) in filter)
        {
            var here = $"{at}/{targetField}";
            if (!Slug.IsValid(targetField)) errors.Add(new(here, "slug", "Def_Err_Type", Both("A filter names a field slug of the target model.", "filter نام فیلدی از مدل مقصد را می‌آورد.")));
            var by = Str(value);
            if (by is null || !slugs.Contains(by)) errors.UnknownField(here, Both($"'{by}' is not a field of the model.", $"«{by}» فیلدی از این مدل نیست."));
            else if (by == own) errors.Add(new(here, "self-reference", "Def_Err_Type", Both("A lookup is not filtered by itself.", "یک فیلد ارجاعی با خودش پالایش نمی‌شود.")));
        }
    }

    /// <summary>The models the lookups point to (SCRUM-1302: a platform entity, entity:{Name}, is no definition) and the value lists of the choice fields (SCRUM-1425).</summary>
    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [];
        var fields = Objects(root["fields"]).ToList();
        var models = fields.SelectMany(TargetsOf).OfType<string>().Where(target => RecordEntityLookups.EntityName(target) is null).Select(target => new DefinitionRef(Kind, target, "lookup"));
        var lists = fields.Select(f => Str(f["list"])).OfType<string>().Select(list => new DefinitionRef("reference-data", list, "choice"));
        return models.Concat(lists).Distinct().ToList();
    }

    /// <summary>The target of a lookup or, SCRUM-1302 (A8), the targets of a reference.</summary>
    private static IEnumerable<string?> TargetsOf(JsonObject field)
    {
        if (Str(field["type"]) == "lookup") return [Str(field["target"])];
        return ModelReferences.TargetsOf(field) ?? [];
    }
}

/// <summary>
/// SCRUM-1252: a screen, one of the four definition kinds, written only where the default from the model is not good enough. Key <c>module.model.screen</c>, or <c>module.screen</c> for a module
/// screen. It arranges the model's fields and owns nothing about the data. Here: <c>purpose</c> is list, detail, form, dashboard or custom; SCRUM-1259 (design §3.1a): fields are named by slug
/// (lookup paths allowed) and a property that belongs to the model is refused (<see cref="ScreenFields"/>); the fields against the model are checked with the key by <c>ScreenFieldsCheck</c>.
/// </summary>
public sealed class ScreenDefinitionKind : IDefinitionKind
{
    public const string Kind = SlugKinds.Screen;
    public static readonly IReadOnlyList<string> Purposes = ["list", "detail", "form", "dashboard", "custom"];

    public string Key => Kind;

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A screen is an object.")];
        var errors = new List<DefinitionFieldError>();
        if (root["purpose"] is { } purpose && !IsOneOf(purpose, Purposes))
            errors.Add(new("/purpose", "unknown-purpose", "Def_Err_Type", "purpose is one of " + string.Join(", ", Purposes) + "."));
        errors.AddRange(ScreenFields.Validate(root));   // SCRUM-1259, design §3.1a: fields by slug only, nothing that belongs to the model; the fields against the model: ScreenFieldsCheck
        // SCRUM-1270: the screen's own texts (in fa and en) and where a form opens
        foreach (var label in new[] { "newLabel", "openLabel" })
            if (root[label] is { } text) DataSourceDefinitionKind.CheckLabel(text, "/" + label, errors);
        if (root["titles"] is JsonObject titles)
            foreach (var (mode, text) in titles)
            {
                if (mode is not ("create" or "edit")) errors.Unknown("/titles/" + mode, "titles has create and edit.");
                else DataSourceDefinitionKind.CheckLabel(text, "/titles/" + mode, errors);
            }
        else if (root["titles"] is not null) errors.WrongType("/titles", "titles is { create, edit }, each a text in fa and en.");
        errors.Expect(root["openIn"], n => IsOneOf(n, ScreenArrangement.OpenIns), "/openIn", "openIn is " + string.Join(" or ", ScreenArrangement.OpenIns) + ".");
        // SCRUM-1270: where the derived save goes, and the buttons a derived list offers
        errors.Expect(root["afterSave"], n => IsOneOf(n, ScreenArrangement.AfterSaves), "/afterSave",
            "afterSave is " + string.Join(" or ", ScreenArrangement.AfterSaves) + ": where a save of the form goes.");
        errors.Expect(root["buttons"], n => IsListOf(n, ScreenArrangement.ButtonNames), "/buttons",
            "buttons is a list of " + string.Join(", ", ScreenArrangement.ButtonNames) + ": the buttons a list offers.");
        // SCRUM-1270: the modes the form (derived or the screen's own) and the save offer ([] for none)
        errors.Expect(root["modes"], n => IsListOf(n, ScreenArrangement.ModeNames), "/modes",
            "modes is a list of " + string.Join(", ", ScreenArrangement.ModeNames) + ": the modes the form offers ([] for none); a mode left out is not offered at its address.");
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
