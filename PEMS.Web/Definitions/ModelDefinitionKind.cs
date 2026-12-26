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
        if (root["fields"] is not JsonArray fields) { errors.Add(new("/fields", "required", "Def_Err_Required", "fields is the list of the model's fields.")); return errors; }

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
        if (fields[i] is not JsonObject f) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A field is an object.")); return; }
        KindChecks.UnknownProperties(f, at, FieldProperties, errors);
        var slug = KindChecks.Str(f["slug"]);
        if (!Slug.IsValid(slug)) errors.Add(new(at + "/slug", "slug", "Def_Err_Type", "slug is lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
        else if (Slug.IsReserved(SlugKinds.Field, slug!)) errors.Add(new(at + "/slug", "reserved", "Def_Err_Type", $"'{slug}' is a system column of every table."));
        else if (!slugs.Add(slug!)) errors.Add(new(at + "/slug", "duplicate", "Def_Err_Type", $"Two fields have the slug '{slug}'."));
        var type = KindChecks.Str(f["type"]);
        if (type is null || !Types.Contains(type)) errors.Add(new(at + "/type", "unknown-type", "Def_Err_Type", "type is one of " + string.Join(", ", Types.Order(StringComparer.Ordinal)) + "."));
        if (!KindChecks.IsText(f["title"])) errors.Add(new(at + "/title", "required", "Def_Err_Required", "title is a text in fa and en."));
        if (f["help"] is { } help && !KindChecks.IsText(help)) errors.Add(new(at + "/help", "wrong-type", "Def_Err_Type", "help is a text in fa and en."));
        if (f["shortTitle"] is { } shortTitle && !KindChecks.IsText(shortTitle)) errors.Add(new(at + "/shortTitle", "wrong-type", "Def_Err_Type", "shortTitle is a text in fa and en: the header of the field's list column."));   // SCRUM-1270
        var maxLength = Int(f["maxLength"]);
        if (f["maxLength"] is not null && maxLength is not (>= 1 and <= 4000)) errors.Add(new(at + "/maxLength", "range", "Def_Err_Type", "maxLength is a whole number from 1 to 4000."));
        var precision = Int(f["precision"]) ?? 18;
        var scale = Int(f["scale"]) ?? 2;
        if (precision is < 1 or > 38 || scale < 0 || scale > precision) errors.Add(new(at + "/precision", "range", "Def_Err_Type", "precision is 1 to 38 and scale 0 to precision."));
        ValidateTarget(f, type, slug, at, fields, errors);
        ValidateValue(f, type, at, fields, errors);
        if (type == "text" && maxLength is null && f["multiline"] is JsonValue ml && ml.TryGetValue<bool>(out var multi) && multi && slug is not null) unindexable.Add(slug);
        ValidateChoices(root, f, type, slug, at, errors);
    }

    /// <summary>What a field points to and how it is shown: the target of a lookup or a reference, a tree, the format of a text, the label of a platform entity and the Persian twin.</summary>
    private static void ValidateTarget(JsonObject f, string? type, string? slug, string at, JsonArray fields, List<DefinitionFieldError> errors)
    {
        // SCRUM-1302 (E1-A9 part a): or a platform entity of the catalog, entity:{Name}, labelled by one of its readable properties (targetLabel); the catalog is checked at start
        var entityTarget = type == "lookup" && RecordEntityLookups.EntityTarget.IsMatch(KindChecks.Str(f["target"]) ?? "");
        if (type == "lookup" && !entityTarget && !Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(f["target"]), out _, out _, out _))
            errors.Add(new(at + "/target", "required", "Def_Err_Required", Both("A lookup names the model it points to as module.model (slugs), or a platform entity as entity:{Name}.", "فیلد ارجاعی مدل مقصد را به شکل module.model، یا موجودیت سامانه را به شکل entity:{Name} نام می‌برد.")));
        // SCRUM-1302 (A13): the formats of stream E's components: profile and maxFileMb on a file (RecordFiles), format html and images on a text (RecordHtml), rank on a decimal (after the loop)
        errors.AddRange(RecordFiles.Check(f, at));
        ModelLabelWith.Validate(f, at, errors);   // SCRUM-1250 (E6b)
        ModelReferences.Validate(f, at, errors);   // SCRUM-1302 (A8): a reference's targets
        if (f["format"] is { } format && (type != "text" || !RecordHtml.IsHtml(KindChecks.Str(format))))
            errors.Add(new(at + "/format", "wrong-type", "Def_Err_Type", Both("format is html, on a text field.", "format مقدار html است، روی فیلد متنی.")));
        if (f["images"] is { } imagesNode && (!RecordHtml.IsHtml(KindChecks.Str(f["format"])) || imagesNode is not JsonValue imv || !imv.TryGetValue<bool>(out _)))
            errors.Add(new(at + "/images", "wrong-type", "Def_Err_Type", Both("images is true or false, on a field of format html.", "images مقدار true یا false است، روی فیلد با format html.")));
        if (f[ConvertedKeys.FormerOptions] is { } former && (f["choices"] is null || KindChecks.Str(former) is not { } list || !RecordSql.TypeKey.IsMatch(list)))
            errors.Add(new($"{at}/{ConvertedKeys.FormerOptions}", "wrong-type", "Def_Err_Type", Both("formerOptions is the key of the choice list the choices of this field replaced.", "formerOptions کلید فهرستی است که گزینه‌های این فیلد جای آن را گرفته‌اند.")));
        if (f["rank"] is not null && type != "decimal")
            errors.Add(new(at + "/rank", "wrong-type", "Def_Err_Type", Both("rank belongs to a decimal field.", "rank متعلق به فیلد اعشاری است.")));
        // SCRUM-1302 (E1-A7, A11): tree (a bool on a lookup; the start check holds it to the model itself) and its maxDepth (2 to 50, with tree only)
        if (f["tree"] is { } tree && (type != "lookup" || entityTarget || tree is not JsonValue tv || !tv.TryGetValue<bool>(out _)))
            errors.Add(new(at + "/tree", "wrong-type", "Def_Err_Type", Both("tree is true or false, on a lookup of the model to itself.", "tree مقدار true یا false است، روی فیلد ارجاعیِ مدل به خودش.")));
        if (f["maxDepth"] is { } maxDepth && (f["tree"] is not JsonValue treeOn || !treeOn.TryGetValue<bool>(out var isTree) || !isTree
                                              || maxDepth is not JsonValue mv || !mv.TryGetValue<int>(out var depth) || depth is < RecordTrees.MinDepth or > RecordTrees.MaxDepth))
            errors.Add(new(at + "/maxDepth", "out-of-range", "Def_Err_Range", Both($"maxDepth is a whole number from {RecordTrees.MinDepth} to {RecordTrees.MaxDepth}, with tree.", $"maxDepth عددی صحیح از {RecordTrees.MinDepth} تا {RecordTrees.MaxDepth} است، همراه tree.")));
        // SCRUM-1302 (E1-A1): requireActive, a bool on a lookup to a model (the target row must exist and be active when the value is set or changed)
        if (f["requireActive"] is { } requireActive && (type != "lookup" || entityTarget || requireActive is not JsonValue rav || !rav.TryGetValue<bool>(out _)))
            errors.Add(new(at + "/requireActive", "wrong-type", "Def_Err_Type", Both("requireActive is true or false, on a lookup to a model.", "requireActive مقدار true یا false است، روی فیلد ارجاعی به یک مدل.")));
        // SCRUM-1250 (wave 2): mustExist, on a lookup to an entity: { "where": { "IsActive": true }, "message": { "fa", "en" } } (RecordWrites.EntityLookupProblemAsync)
        if (f["mustExist"] is { } mustExist && (!entityTarget || mustExist is not JsonObject me || me.Any(p => !CatalogInputs.Of("model.field.mustExist").Contains(p.Key)) || !KindChecks.IsText(me["message"])
                || me["where"] is { } mw && (mw is not JsonObject mwo || mwo.Count == 0 || mwo.Any(w => !System.Text.RegularExpressions.Regex.IsMatch(w.Key, "^[A-Za-z][A-Za-z0-9]{0,63}$") || w.Value is not JsonValue))))
            errors.Add(new(at + "/mustExist", "wrong-type", "Def_Err_Type", Both("mustExist is { where, message } on a lookup to an entity: the row must exist (and hold the where values) when the value is set or changed; message is the refusal in fa and en.", "mustExist به شکل { where, message } روی فیلد ارجاعی به یک موجودیت است: ردیف باید وجود داشته باشد (و مقادیر where را داشته باشد)؛ message متن رد به فارسی و انگلیسی است.")));
        if (entityTarget && f["targetLabel"] is null)
            errors.Add(new(at + "/targetLabel", "required", "Def_Err_Required", Both("A lookup to a platform entity names the property that labels it (targetLabel).", "ارجاع به موجودیت سامانه ویژگی برچسب آن را نام می‌برد (targetLabel).")));
        else if (f["targetLabel"] is { } targetLabel && (!(entityTarget || ModelReferences.TargetsOf(f)?.Any(t => RecordEntityLookups.EntityName(t) is not null) == true)   // SCRUM-1302 (A8): or a reference with an entity target
                     || !(RecordLookups.Label.IsMatch(KindChecks.Str(targetLabel) ?? "")
                          // SCRUM-1250 (wave 2, P6): or a template of property names ("{FirstName} {LastName}"), on a lookup
                          || type == "lookup" && EntityLabel.IsTemplate(KindChecks.Str(targetLabel)) && RecordLookups.IsLabel(KindChecks.Str(targetLabel)) && RecordLookups.Names(KindChecks.Str(targetLabel)!).All(n => RecordLookups.Label.IsMatch(n) || RecordLookups.IsPath(n)))))
            errors.Add(new(at + "/targetLabel", "wrong-type", "Def_Err_Type", Both("targetLabel is a property name of the platform entity a lookup points to (entity:{Name}), or a template of property names such as \"{FirstName} {LastName}\".", "targetLabel نام ویژگی موجودیت سامانه‌ای است که فیلد ارجاعی به آن اشاره می‌کند، یا الگویی از نام ویژگی‌ها مانند \"{FirstName} {LastName}\".")));
        // SCRUM-1250 (wave 2, P6): the Persian twin of a text field: another text field of the model, shown to a Persian reader when it is not empty
        if (f["twin"] is { } twin && (type != "text" || !Slug.IsValid(KindChecks.Str(twin)) || KindChecks.Str(twin) == slug
                || !fields.OfType<JsonObject>().Any(o => KindChecks.Str(o["slug"]) == KindChecks.Str(twin) && KindChecks.Str(o["type"]) == "text" && o["twin"] is null)))
            errors.Add(new(at + "/twin", "wrong-type", "Def_Err_Type", Both("twin is the slug of another text field of the model (one that names no twin itself), on a text field: a Persian reader sees it when it is not empty.", "twin نامک فیلد متنی دیگری از همین مدل است (که خودش twin ندارد)، روی فیلد متنی: خواننده فارسی‌زبان آن را می‌بیند اگر خالی نباشد.")));
    }

    /// <summary>The values a field takes: normalized, numbered, worked out by a formula or summed up, and the roles that read or write it.</summary>
    private static void ValidateValue(JsonObject f, string? type, string at, JsonArray fields, List<DefinitionFieldError> errors)
    {
        // SCRUM-1250 (wave 2, batch B): P16 normalize and sanitize, P13 clampInsteadOfRefuse and default.next, P15 codec
        FieldNormalize.Validate(f, type, at, fields, errors);
        RecordNumberScheme.Validate(f, type, at, fields, errors);   // SCRUM-1250 (ERP round 1): numberingScheme
        FieldCodecs.Validate(f, type, at, errors);
        // SCRUM-1259 (W2-B): a computed field's formula, and the roles that may read or write the field (the model owns them, design §3.1a)
        if (f["formula"] is { } formula && KindChecks.Str(formula) is not { Length: > 0 and <= 2000 }) errors.Add(new(at + "/formula", "wrong-type", "Def_Err_Type", "formula is a text of at most 2000 characters."));
        // SCRUM-1263: the engine works the formula out on every write (root values: the row; a slug with a dash is read as values['due-date']), so it compiles and fits a field it can fill
        else if (KindChecks.Str(f["formula"]) is { } source)
        {
            if (type is not null && !CanCompute(type)) errors.Add(new(at + "/formula", "wrong-type", "Def_Err_Type", "A formula is for a text, number, decimal, date, datetime, bool or choice field."));
            else if (!PEMS.Application.Expressions.ExpressionCompiler.TryCompile(source, out _, out var ex, FormulaRoots)) errors.Add(new(at + "/formula", "invalid-expression", "Def_Err_Expression", "formula does not compile: " + ex!.Message));
            if (f["default"] is not null) errors.Add(new(at + "/default", "overlap", "Def_Err_Type", "A field with a formula is worked out by the engine, so it has no default."));
            if (ComputedSettings.Asked(source) && f["settings"] is null) errors.Add(new(at + "/settings", "required", "Def_Err_Required", "The formula reads settings, so it names the settings record type or model (settings)."));
        }
        // SCRUM-1263: the settings a formula reads, the newest active row of a record type or a model (as a record type's computed field, SCRUM-1027)
        if (f["settings"] is { } settings)
        {
            if (f["formula"] is null) errors.Add(new(at + "/settings", "wrong-type", "Def_Err_Type", "settings is for a field with a formula."));
            ComputedSettings.Check(settings, at + "/settings", fields.OfType<JsonObject>().Select(x => KindChecks.Str(x["slug"])), errors);
        }
        foreach (var access in new[] { "read", "write" })
            if (f[access] is { } roles && (roles is not JsonArray roleList || roleList.Count == 0 || roleList.Any(r => KindChecks.Str(r) is not { Length: > 0 and <= 256 })))
                errors.Add(new(at + "/" + access, "wrong-type", "Def_Err_Type", access + " is a list of role names."));
        if (type is not null) RecordRollups.Validate(f, type, at, errors);   // SCRUM-1260: a total of child rows, as a record type's rollup field
        // SCRUM-1284: a field that is unique among the rows (true or false), and a numbered text field (not with a formula), as a record type's
        RecordTypeKind.ValidateUniqueField(f, at, errors);
        RecordTypeKind.ValidateNumbering(f, type, at, "formula", errors, tokens: true);   // SCRUM-1302 (A9): a model's pattern may hold lookup tokens
    }

    /// <summary>What names other fields of the model, a later one too: the filter of a lookup, the tokens of a number and a rank.</summary>
    private static void ValidateReferences(JsonArray fields, HashSet<string> slugs, List<DefinitionFieldError> errors)
    {
        // SCRUM-1302 (E1-A8): a lookup's filter names own fields of the model, any of them (a later field too)
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i] is JsonObject lf && lf["filter"] is { } filterNode) ValidateFilter(lf, filterNode, $"/fields/{i}/filter", slugs, errors);
            // SCRUM-1302 (A9): a numbering token {field:x.y} starts with a lookup x of the model (its target's field y is read at the save)
            // SCRUM-1250 (wave 2, P11): a composed pattern reads own fields and, through any lookup, the fields of a model or the properties of a platform entity
            if (fields[i] is JsonObject cf && KindChecks.Str(cf["numbering"]) is { } composed && RecordNumbers.IsComposed(composed))
            {
                if (RecordNumbers.Problem(composed, n => KindChecks.Str(fields.OfType<JsonObject>().FirstOrDefault(o => KindChecks.Str(o["slug"]) == n)?["type"]), withId: false) is { } numberProblem)
                    errors.Add(new($"/fields/{i}/numbering", "unknown-field", "Def_Err_UnknownField", numberProblem));
            }
            else if (fields[i] is JsonObject nf && KindChecks.Str(nf["numbering"]) is { } numberingPattern)
                foreach (var path in RecordNumbering.Tokens(numberingPattern))
                    if (fields.OfType<JsonObject>().FirstOrDefault(o => KindChecks.Str(o["slug"]) == path.Split('.')[0]) is not { } tokenField || KindChecks.Str(tokenField["type"]) != "lookup"
                        || (RecordEntityLookups.EntityName(KindChecks.Str(tokenField["target"])) is not null && path.Split('.')[1] != RecordNumbering.IdToken))   // SCRUM-1250 (E10): {field:x.id} on any lookup
                        errors.Add(new($"/fields/{i}/numbering", "unknown-field", "Def_Err_UnknownField", Both($"The token {{field:{path}}} starts with a lookup of the model to a model ({{field:x.id}}: any lookup).", $"توکن {{field:{path}}} با فیلد ارجاعیِ مدل به یک مدل آغاز می‌شود.")));
            if (fields[i] is JsonObject rf && KindChecks.Str(rf["type"]) == "decimal") RecordRanks.Validate(rf["rank"], slugs.Append("is-active").ToList(), $"/fields/{i}/rank", errors);   // SCRUM-1302 (A13)
        }
    }

    /// <summary>The other sections of the model, each checked by the part of the engine that reads it, against the model's own fields.</summary>
    private void ValidateSections(JsonObject root, JsonArray fields, HashSet<string> slugs, List<DefinitionFieldError> errors)
    {
        // SCRUM-1260: the save rules, the global search and the daily reminders of the model, checked as a record type's against the model's own slugs
        var parsed = ModelRecords.Parse("model", "draft", root);
        RecordRules.Validate(ParameterSettings.WithChoices(root["rules"], parsed.Fields), parsed, errors);
        RecordSearch.Validate(root["search"], parsed, errors);
        RecordReminders.Validate(root["reminders"], parsed, errors);
        RecordFollows.Validate(root["follows"], parsed, catalog ?? PlatformCatalog.Value, errors);   // SCRUM-1130
        ModelPersons.Validate(root, parsed, errors);   // SCRUM-1415
        RecordIndex.Validate(root["index"], parsed, errors);   // SCRUM-1250 (wave 2f)
        // SCRUM-1270: the rows each role sees (as a record type's rowAccess), and the record type the model was converted from (its table moves once, ModelSchemaApplier)
        RecordRowAccess.Validate(root["rowAccess"], parsed, errors);
        RecordGates.Validate(root["gates"], root["conditions"], parsed, errors);   // SCRUM-1250 (wave 2, P19): the named row gates
        RecordPhaseAccess.Validate(root[RecordPhaseAccess.Property], parsed, errors);   // SCRUM-1250 (ERP round 1): what each phase lets a user do with a part of a record
        // SCRUM-1302 (A7): a model may adopt a catalog entity's dbo table
        if (root["adopt"] is not null)
            ModelAdoptions.Validate(root, fields.OfType<JsonObject>().Where(f => Slug.IsValid(KindChecks.Str(f["slug"]))).GroupBy(f => KindChecks.Str(f["slug"])!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => KindChecks.Str(g.First()["type"]), StringComparer.Ordinal), catalog ?? PlatformCatalog.Value, errors,
                fields.OfType<JsonObject>().Where(f => Slug.IsValid(KindChecks.Str(f["slug"])) && ModelReferences.TargetsOf(f) is not null).GroupBy(f => KindChecks.Str(f["slug"])!, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => ModelReferences.TargetsOf(g.First())!, StringComparer.Ordinal));   // SCRUM-1302 (A8): the targets of a reference on two columns
        FieldChange.Validate(root, slugs, errors);   // SCRUM-1418
        AdoptedTables.Check(FieldChange.EarlierAdopt(root), catalog ?? PlatformCatalog.Value, RecordWhere.Model, errors);   // SCRUM-1398
        ModelSingletons.Validate(root, errors);   // SCRUM-1302 (A12)
        // SCRUM-1250 (T3): detailPage is a path of this site with {id} where the record id goes (the page My Work, the search and the reminders open for a record)
        if (root["detailPage"] is { } dp && (KindChecks.Str(dp) is not { } detailPath || !detailPath.StartsWith('/') || detailPath.StartsWith("//") || !detailPath.Contains(ModelAddresses.IdSlot, StringComparison.Ordinal)))
            errors.Add(new("/detailPage", "invalid-redirect", "Def_Err_Redirect", "detailPage is a path of this site with {id} where the record id goes, for example /p/x-details?id={id}."));
        ModelRights.Validate(root, errors);   // SCRUM-1302 (G-CE)
        RecordTypeKind.ValidateListPage(root, errors);
        ModelOpenAccess.Validate(root, errors);   // SCRUM-1250 (E6)
        ModelDerivedOff.Validate(root, errors);   // SCRUM-1250 (E6c)
        RecordFieldGrants.Validate(root, errors);   // SCRUM-1398
        FixedAccess.Validate(root, errors);
        ModelAttachments.Validate(root[ModelAttachments.Property], parsed, errors);   // SCRUM-1250 (E7): the files of a record, a part of the model
        { var linkErrors = new List<DefinitionFieldError>(); ModelLinks.Validate(root[ModelLinks.Property], "/" + ModelLinks.Property, linkErrors); ModelLinks.ValidatePalette(root[ModelLinks.PaletteProperty], "/" + ModelLinks.PaletteProperty, linkErrors); errors.AddRange(linkErrors); }   // SCRUM-1250 (wave 3, E6): the page of a record by document type
        ModelSystemTables.Validate(root, errors);   // SCRUM-1302 (SCRUM-1292)
        RecordTypeKind.ValidateUnique(root["unique"], parsed, errors);   // SCRUM-1284: the unique rules over several fields (system columns included), as a record type's
        ModelLegacy.Validate(root["legacy"], fields.OfType<JsonObject>().Select(f => (Slug: KindChecks.Str(f["slug"]), Type: KindChecks.Str(f["type"]))).Where(f => f.Slug is not null)
            .GroupBy(f => f.Slug!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal), errors);
    }

    /// <summary>The title field, the workflow and the indexes.</summary>
    private static void ValidateIndexes(JsonObject root, HashSet<string> slugs, HashSet<string> unindexable, List<DefinitionFieldError> errors)
    {
        var known = slugs.Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);
        if (root["titleField"] is { } tf && (KindChecks.Str(tf) is not { } title || !known.Contains(title))) errors.Add(new("/titleField", "unknown-field", "Def_Err_UnknownField", "titleField is the slug of a field."));
        if (root["workflow"] is { } wf && !Slug.IsValid(KindChecks.Str(wf))) errors.Add(new("/workflow", "slug", "Def_Err_Type", "workflow is the slug of the model's workflow."));
        if (root["indexes"] is not { } indexesNode) return;
        if (indexesNode is not JsonArray indexes) { errors.Add(new("/indexes", "wrong-type", "Def_Err_Type", "indexes is a list.")); return; }
        for (var i = 0; i < indexes.Count; i++)
        {
            var at = $"/indexes/{i}";
            if (indexes[i] is not JsonObject index) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An index is an object.")); continue; }
            KindChecks.UnknownProperties(index, at, IndexProperties, errors);
            var names = (index["fields"] as JsonArray ?? []).Select(KindChecks.Str).ToList();
            if (names.Count == 0) errors.Add(new(at + "/fields", "required", "Def_Err_Required", "An index names one field or more."));
            foreach (var n in names)
                if (n is null || !known.Contains(n)) errors.Add(new(at + "/fields", "unknown-field", "Def_Err_UnknownField", $"'{n}' is not a field of the model."));
                else if (unindexable.Contains(n)) errors.Add(new(at + "/fields", "unindexable", "Def_Err_Type", $"'{n}' is a long text with no maxLength; it cannot be indexed."));
        }
    }

    private static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    /// <summary>SCRUM-1302: the most entries of a lookup's <c>filter</c>.</summary>
    public const int MaxFilters = 3;

    /// <summary>The choices of a field (SCRUM-1420: of a text field offered, not enforced; SCRUM-1425: of a number too), or the value list it takes them from.</summary>
    private static void ValidateChoices(JsonObject root, JsonObject f, string? type, string? slug, string at, List<DefinitionFieldError> errors)
    {
        // SCRUM-1425: a choice field may take its choices from a value list whose rows an administrator edits, as a record type's
        if (f["list"] is { } rows && (type != "choice" || f["choices"] is not null || KindChecks.Str(rows) is not { Length: > 0 and <= 80 }))
            errors.Add(new(at + "/list", "wrong-type", "Def_Err_Type", Both("list is the key of a value list, for a choice field without its own choices.", "list کلید یک فهرست مقدار است، برای فیلد انتخابی بدون گزینه‌های خودش.")));
        if (f["choices"] is not { } choices) return;
        // SCRUM-1420: the choices of a text field are offered, not enforced
        // SCRUM-1425: and those of a number (a level from 1 to 5), each with the number the row holds as its value
        if (type is not (null or "choice" or "text" or "number" or "decimal")) errors.Add(new(at + "/choices", "wrong-type", "Def_Err_Type", Both("choices is for a choice, a text or a number field.", "choices برای فیلد انتخابی، متنی یا عددی است.")));
        if (choices is not JsonArray list) { errors.Add(new(at + "/choices", "wrong-type", "Def_Err_Type", "choices is a list.")); return; }
        var (seen, held) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        for (var c = 0; c < list.Count; c++)
        {
            var cat = $"{at}/choices/{c}";
            if (list[c] is not JsonObject choice) { errors.Add(new(cat, "wrong-type", "Def_Err_Type", "A choice is an object.")); continue; }
            KindChecks.UnknownProperties(choice, cat, ChoiceProperties, errors);
            var cs = KindChecks.Str(choice["slug"]);
            if (!Slug.IsValid(cs)) errors.Add(new(cat + "/slug", "slug", "Def_Err_Type", "slug is lowercase letters, digits and single dashes, a letter first, at most 60 characters."));
            else if (!seen.Add(cs!)) errors.Add(new(cat + "/slug", "duplicate", "Def_Err_Type", $"Two choices have the slug '{cs}'."));
            // SCRUM-1420: the word an old table keeps for the choice; not beside the map of an adopted column, which keeps the slug in the model
            if (choice["value"] is { } word && (KindChecks.Str(word) is not { Length: <= 100 } || (((root["adopt"] as JsonObject)?["columns"] as JsonObject)?[slug ?? ""] as JsonObject)?["values"] is not null))
                errors.Add(new(cat + "/value", "wrong-type", "Def_Err_Type",
                    Both("value is the text the table keeps, at most 100 characters, on a field without a map of values.", "value متنی است که جدول نگه می‌دارد، حداکثر ۱۰۰ نویسه، روی فیلدی بدون نگاشت values.")));
            else if (type is "number" or "decimal" && !decimal.TryParse(KindChecks.Str(choice["value"]), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _))
                errors.Add(new(cat + "/value", "wrong-type", "Def_Err_Type", Both("A choice of a number field has the number as its value.", "گزینهٔ یک فیلد عددی، عدد را در value دارد.")));
            else if ((KindChecks.Str(choice["value"]) ?? cs) is { } kept && !held.Add(kept)) errors.Add(new(cat + "/value", "duplicate", "Def_Err_Type", Both($"Two choices hold '{kept}'.", $"دو گزینه مقدار '{kept}' دارند.")));
            if (!KindChecks.IsText(choice["title"])) errors.Add(new(cat + "/title", "required", "Def_Err_Required", "title is a text in fa and en."));
        }
    }

    /// <summary>
    /// SCRUM-1302 (E1-A8): a lookup's <c>filter</c> is an object of 1 to <see cref="MaxFilters"/> entries, each a field slug of the target model to a field slug of this model other than the
    /// lookup itself (the target's fields are read at run time: a slug that is not one matches no row).
    /// </summary>
    private static void ValidateFilter(JsonObject field, JsonNode node, string at, IReadOnlySet<string> slugs, List<DefinitionFieldError> errors)
    {
        if (KindChecks.Str(field["type"]) != "lookup" || RecordEntityLookups.EntityName(KindChecks.Str(field["target"])) is not null || node is not JsonObject filter || filter.Count == 0)
        {
            errors.Add(new(at, "wrong-type", "Def_Err_Type", Both("filter is for a lookup field to a model: { target field: own field }, 1 to 3 entries.", "filter برای فیلد ارجاعی به یک مدل است: { فیلد مقصد: فیلد خود }، 1 تا 3 مورد.")));
            return;
        }
        if (filter.Count > MaxFilters) errors.Add(new(at, "too-many", "Def_Err_Range", Both($"A filter has at most {MaxFilters} entries.", $"filter حداکثر {MaxFilters} مورد دارد.")));
        var own = KindChecks.Str(field["slug"]);
        foreach (var (targetField, value) in filter)
        {
            if (!Slug.IsValid(targetField)) errors.Add(new($"{at}/{targetField}", "slug", "Def_Err_Type", Both("A filter names a field slug of the target model.", "filter نام فیلدی از مدل مقصد را می‌آورد.")));
            var by = KindChecks.Str(value);
            if (by is null || !slugs.Contains(by)) errors.Add(new($"{at}/{targetField}", "unknown-field", "Def_Err_UnknownField", Both($"'{by}' is not a field of the model.", $"«{by}» فیلدی از این مدل نیست.")));
            else if (by == own) errors.Add(new($"{at}/{targetField}", "self-reference", "Def_Err_Type", Both("A lookup is not filtered by itself.", "یک فیلد ارجاعی با خودش پالایش نمی‌شود.")));
        }
    }

    /// <summary>SCRUM-1302: a definition message in en and then fa (every user-visible text is in both), as the record type kind writes them.</summary>
    private static string Both(string en, string fa) => en + " | " + fa;

    /// <summary>The models the lookups point to (SCRUM-1302: a platform entity, entity:{Name}, is no definition) and the value lists of the choice fields (SCRUM-1425).</summary>
    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [];
        return (root["fields"] as JsonArray ?? []).OfType<JsonObject>()
            .SelectMany(f => KindChecks.Str(f["type"]) == "lookup" ? new[] { KindChecks.Str(f["target"]) } : (IEnumerable<string?>)(ModelReferences.TargetsOf(f) ?? Array.Empty<string>()))   // SCRUM-1302 (A8): and the models a reference points to
            .Where(target => target is not null && RecordEntityLookups.EntityName(target) is null)
            .Select(target => new DefinitionRef(Kind, target!, "lookup"))
            .Concat((root["fields"] as JsonArray ?? []).OfType<JsonObject>().Select(f => KindChecks.Str(f["list"])).OfType<string>().Select(list => new DefinitionRef("reference-data", list, "choice")))
            .Distinct().ToList();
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
        if (root["purpose"] is { } purpose && (KindChecks.Str(purpose) is not { } p || !Purposes.Contains(p)))
            errors.Add(new("/purpose", "unknown-purpose", "Def_Err_Type", "purpose is one of " + string.Join(", ", Purposes) + "."));
        errors.AddRange(ScreenFields.Validate(root));   // SCRUM-1259, design §3.1a: fields by slug only, nothing that belongs to the model; the fields against the model: ScreenFieldsCheck
        // SCRUM-1270: the screen's own texts (in fa and en) and where a form opens
        if (root["newLabel"] is { } newLabel) DataSourceDefinitionKind.CheckLabel(newLabel, "/newLabel", errors);
        if (root["openLabel"] is { } openLabel) DataSourceDefinitionKind.CheckLabel(openLabel, "/openLabel", errors);
        if (root["titles"] is { } titles)
        {
            if (titles is not JsonObject titleTexts) errors.Add(new("/titles", "wrong-type", "Def_Err_Type", "titles is { create, edit }, each a text in fa and en."));
            else
                foreach (var (mode, text) in titleTexts)
                {
                    if (mode is not ("create" or "edit")) errors.Add(new("/titles/" + mode, "unknown-property", "Def_Err_UnknownProperty", "titles has create and edit."));
                    else DataSourceDefinitionKind.CheckLabel(text, "/titles/" + mode, errors);
                }
        }
        if (root["openIn"] is { } openIn && (KindChecks.Str(openIn) is not { } where || !ScreenArrangement.OpenIns.Contains(where)))
            errors.Add(new("/openIn", "wrong-type", "Def_Err_Type", "openIn is " + string.Join(" or ", ScreenArrangement.OpenIns) + "."));
        // SCRUM-1270: where the derived save goes, and the buttons a derived list offers
        if (root["afterSave"] is { } afterSave && (KindChecks.Str(afterSave) is not { } after || !ScreenArrangement.AfterSaves.Contains(after)))
            errors.Add(new("/afterSave", "wrong-type", "Def_Err_Type", "afterSave is " + string.Join(" or ", ScreenArrangement.AfterSaves) + ": where a save of the form goes."));
        if (root["buttons"] is { } buttons && (buttons is not JsonArray buttonList || buttonList.Any(b => KindChecks.Str(b) is not { } name || !ScreenArrangement.ButtonNames.Contains(name))))
            errors.Add(new("/buttons", "wrong-type", "Def_Err_Type", "buttons is a list of " + string.Join(", ", ScreenArrangement.ButtonNames) + ": the buttons a list offers."));
        // SCRUM-1270: the modes the form (derived or the screen's own) and the save offer ([] for none)
        if (root["modes"] is { } modes && (modes is not JsonArray modeList || modeList.Any(m => KindChecks.Str(m) is not { } name || !ScreenArrangement.ModeNames.Contains(name))))
            errors.Add(new("/modes", "wrong-type", "Def_Err_Type", "modes is a list of " + string.Join(", ", ScreenArrangement.ModeNames) + ": the modes the form offers ([] for none); a mode left out is not offered at its address."));
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
