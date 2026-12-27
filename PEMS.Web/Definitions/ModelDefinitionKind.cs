using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// a model, one of the four definition kinds. Key <c>module.model</c> (slugs); its table is always <c>[module].[model]</c>, made by
/// <see cref="ModelSchemaApplier"/>. Payload: <c>fields</c> (each with <c>slug</c>, <c>type</c>, <c>title</c> in fa and en, and its size), <c>indexes</c>,
/// <c>titleField</c>, <c>workflow</c>. The model owns every fact about the data; a screen only arranges it. A field may also carry <c>formula</c> (a computed
/// field) and <c>read</c> and <c>write</c> (the roles that may read or write it), edited by the model designer. A field's <c>shortTitle</c> (fa and en, the
/// header of its list column; the title otherwise), <c>rowAccess</c> (the rows each role sees, as a record type's) and <c>legacy</c> (the record type it was
/// converted from, <see cref="ModelLegacy"/>). a field's <c>unique</c> and <c>numbering</c>, and the model's <c>unique</c> rules over several fields, checked
/// and read as a record type's. A lookup names the model it points to, <c>"target": "module.model"</c>, and with <c>targetLabel</c> the field or template that
/// labels it. a lookup's <c>filter</c>, <c>{ "&lt;target-field&gt;": "&lt;own-field&gt;" }</c> (1 to 3): the looked-up row must match the record's own fields
/// (a cascading lookup).
/// </summary>
public sealed partial class ModelDefinitionKind(EntityCatalog? catalog = null) : IDefinitionKind
{
    /// <summary>The catalog an <c>adopt</c> names its entity from (the platform's own when none is given).</summary>
    private static readonly Lazy<EntityCatalog> PlatformCatalog = new(EntityCatalog.Default);

    public const string Kind = SlugKinds.Model;

    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "text", "number", "decimal", "date", "datetime", "bool",
        "user", "file", "choice", "status", "lookup", "reference" };

    private static readonly CatalogInputs Properties = CatalogInputs.Of("model");
    private static readonly CatalogInputs FieldProperties = CatalogInputs.Of("model.field");   // labelWith; (wave 2, P6): twin
    private static readonly CatalogInputs ChoiceProperties = CatalogInputs.Of("model.field.choice");
    private static readonly CatalogInputs IndexProperties = CatalogInputs.Of("model.index");

    private const string SlugRule = "slug is lowercase letters, digits and single dashes, a letter first, at most 60 characters.";

    public string Key => Kind;

    /// <summary>The roots a formula reads (the computed fields of the record engine, <see cref="RecordComputed"/>).</summary>
    public static IReadOnlyCollection<string> FormulaRoots => RecordComputed.Roots;

    /// <summary>A field type a formula can fill (not a lookup, user, file or status: those name rows, people, files and workflow states).</summary>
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

    /// <summary>What names other fields of the model, a later one too: the filter of a lookup, the tokens of a number and a rank.</summary>
    private static void ValidateReferences(JsonArray fields, HashSet<string> slugs, List<DefinitionFieldError> errors)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i] is not JsonObject f) continue;
            // a lookup's filter names own fields of the model, any of them (a later field too)
            if (f["filter"] is { } filter) ValidateFilter(f, filter, $"/fields/{i}/filter", slugs, errors);
            if (Str(f["numbering"]) is { } pattern) ValidateNumberTokens(pattern, fields, $"/fields/{i}/numbering", errors);
            if (Str(f["type"]) == "decimal") RecordRanks.Validate(f["rank"], slugs.Append("is-active").ToList(), $"/fields/{i}/rank", errors);
        }
    }

    /// <summary>
    /// a numbering token {field:x.y} starts with a lookup x of the model (its target's field y is read at the save).
    /// a composed pattern reads own fields and, through any lookup, the fields of a model or the properties of a platform entity.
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
            if (Str(lookup?["type"]) != "lookup")   // {field:x.id} on any lookup
                errors.UnknownField(at, Both($"The token {{field:{path}}} starts with a lookup of the model to a model ({{field:x.id}}: "
                    + "any lookup).", $"توکن {{field:{path}}} با فیلد ارجاعیِ مدل به یک مدل آغاز می‌شود."));
        }
    }

    /// <summary>The other sections of the model, each checked by the part of the engine that reads it, against the model's own fields.</summary>
    private void ValidateSections(JsonObject root, JsonArray fields, HashSet<string> slugs, List<DefinitionFieldError> errors)
    {
        var entities = catalog ?? PlatformCatalog.Value;
        // the save rules, the global search and the daily reminders of the model, checked as a record type's against the model's own slugs
        var parsed = ModelRecords.Parse("model", "draft", root);
        RecordRules.Validate(ParameterSettings.WithChoices(root["rules"], parsed.Fields), parsed, errors);
        RecordSearch.Validate(root["search"], parsed, errors);
        RecordReminders.Validate(root["reminders"], parsed, errors);
        RecordFollows.Validate(root["follows"], parsed, errors);
        ModelPersons.Validate(root, parsed, errors);
        RecordIndex.Validate(root["index"], parsed, errors);
        // the rows each role sees (as a record type's rowAccess), and the record type the model was converted from (its table moves once, ModelSchemaApplier)
        RecordRowAccess.Validate(root["rowAccess"], parsed, errors);
        RecordGates.Validate(root["gates"], root["conditions"], parsed, errors);   // the named row gates
        RecordPhaseAccess.Validate(root[RecordPhaseAccess.Property], parsed, errors);   // what each phase lets a user do with a part of a record
        // a model may adopt a catalog entity's dbo table
        if (root["adopt"] is not null)
        {
            var named = fields.OfType<JsonObject>().Where(f => IsSlug(f["slug"])).ToList();
            // the targets of a reference on two columns
            var targets = BySlug(named.Where(f => ModelReferences.TargetsOf(f) is not null), f => ModelReferences.TargetsOf(f)!);
            ModelAdoptions.Validate(root, BySlug(named, f => Str(f["type"])), entities, errors, targets);
        }
        FieldChange.Validate(root, slugs, errors);
        AdoptedTables.Check(FieldChange.EarlierAdopt(root), entities, RecordWhere.Model, errors);
        ModelSingletons.Validate(root, errors);
        // detailPage is a path of this site with {id} where the record id goes (the page My Work, the search and the reminders open for a record)
        if (root["detailPage"] is { } page && !(IsLocalPath(page) && Str(page)!.Contains(ModelAddresses.IdSlot, StringComparison.Ordinal)))
            errors.Add(new("/detailPage", "invalid-redirect", "Def_Err_Redirect",
                "detailPage is a path of this site with {id} where the record id goes, for example /p/x-details?id={id}."));
        ModelRights.Validate(root, errors);
        RecordTypeKind.ValidateListPage(root, errors);
        ModelOpenAccess.Validate(root, errors);
        ModelDerivedOff.Validate(root, errors);
        RecordFieldGrants.Validate(root, errors);
        FixedAccess.Validate(root, errors);
        ModelAttachments.Validate(root[ModelAttachments.Property], parsed, errors);   // the files of a record, a part of the model
        // the page of a record by document type
        ModelLinks.Validate(root[ModelLinks.Property], "/" + ModelLinks.Property, errors);
        ModelLinks.ValidatePalette(root[ModelLinks.PaletteProperty], "/" + ModelLinks.PaletteProperty, errors);
        ModelSystemTables.Validate(root, errors);
        RecordTypeKind.ValidateUnique(root["unique"], parsed, errors);   // the unique rules over several fields (system columns included), as a record type's
        ModelLegacy.Validate(root["legacy"], BySlug(fields.OfType<JsonObject>(), f => Str(f["type"])), errors);
    }

    /// <summary>A value of each field by its slug, the first field when two have the same; a field without a slug is left out.</summary>
    private static Dictionary<string, T> BySlug<T>(IEnumerable<JsonObject> fields, Func<JsonObject, T> value)
        => fields.Where(f => Str(f["slug"]) is not null).GroupBy(f => Str(f["slug"])!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => value(g.First()), StringComparer.Ordinal);

    /// <summary>The title field, the workflow and the indexes.</summary>
    private static void ValidateIndexes(JsonObject root, HashSet<string> slugs, HashSet<string> unindexable, List<DefinitionFieldError> errors)
    {
        var known = slugs.Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);
        if (root["titleField"] is { } title && !IsOneOf(title, known)) errors.UnknownField("/titleField", "titleField is the slug of a field.");
        if (root["workflow"] is { } workflow && !IsSlug(workflow))
            errors.Add(new("/workflow", "slug", "Def_Err_Type", "workflow is the slug of the model's workflow."));
        if (root["indexes"] is not { } node) return;
        if (node is not JsonArray indexes) { errors.WrongType("/indexes", "indexes is a list."); return; }
        foreach (var (index, at) in errors.EachObject(indexes, "/indexes", "An index is an object."))
        {
            KindChecks.UnknownProperties(index, at, IndexProperties, errors);
            var names = (index["fields"] as JsonArray ?? []).Select(Str).ToList();
            if (names.Count == 0) errors.Required(at + "/fields", "An index names one field or more.");
            foreach (var name in names)
                if (name is null || !known.Contains(name)) errors.UnknownField(at + "/fields", $"'{name}' is not a field of the model.");
                else if (unindexable.Contains(name))
                    errors.Add(new(at + "/fields", "unindexable", "Def_Err_Type", $"'{name}' is a long text with no maxLength; it cannot be indexed."));
        }
    }

    /// <summary>The most entries of a lookup's <c>filter</c>.</summary>
    public const int MaxFilters = 3;

    /// <summary>
    /// a lookup's <c>filter</c> is an object of 1 to <see cref="MaxFilters"/> entries, each a field slug of the target model to a field slug of this model
    /// other than the lookup itself (the target's fields are read at run time: a slug that is not one matches no row).
    /// </summary>
    private static void ValidateFilter(JsonObject field, JsonNode node, string at, IReadOnlySet<string> slugs, List<DefinitionFieldError> errors)
    {
        var toModel = Str(field["type"]) == "lookup";
        if (!toModel || node is not JsonObject { Count: > 0 } filter)
        {
            errors.WrongType(at, Both("filter is for a lookup field to a model: "
                + "{ target field: own field }, 1 to 3 entries.", "filter برای فیلد ارجاعی به یک مدل است: { فیلد مقصد: فیلد خود }، 1 تا 3 مورد."));
            return;
        }
        if (filter.Count > MaxFilters)
            errors.Add(new(at, "too-many", "Def_Err_Range", Both($"A filter has at most {MaxFilters} entries.", $"filter حداکثر {MaxFilters} مورد دارد.")));
        var own = Str(field["slug"]);
        foreach (var (targetField, value) in filter)
        {
            var here = $"{at}/{targetField}";
            if (!Slug.IsValid(targetField))
                errors.Add(new(here, "slug", "Def_Err_Type",
                    Both("A filter names a field slug of the target model.", "filter نام فیلدی از مدل مقصد را می‌آورد.")));
            var by = Str(value);
            if (by is null || !slugs.Contains(by)) errors.UnknownField(here, Both($"'{by}' is not a field of the model.", $"«{by}» فیلدی از این مدل نیست."));
            else if (by == own)
                errors.Add(new(here, "self-reference", "Def_Err_Type", Both("A lookup is not filtered by itself.", "یک فیلد ارجاعی با خودش پالایش نمی‌شود.")));
        }
    }

    /// <summary>The models the lookups point to and the value lists of the choice fields .</summary>
    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [];
        var fields = Objects(root["fields"]).ToList();
        var models = fields.SelectMany(TargetsOf).OfType<string>().Select(target => new DefinitionRef(Kind, target, "lookup"));
        var lists = fields.Select(f => Str(f["list"])).OfType<string>().Select(list => new DefinitionRef("reference-data", list, "choice"));
        var taken = BorrowedModelParts.ModelsOf(root).Select(model => new DefinitionRef(Kind, model, "part"));
        return models.Concat(lists).Concat(taken).Distinct().ToList();
    }

    /// <summary>The target of a lookup or, the targets of a reference.</summary>
    private static IEnumerable<string?> TargetsOf(JsonObject field)
    {
        if (Str(field["type"]) == "lookup") return [Str(field["target"])];
        return ModelReferences.TargetsOf(field) ?? [];
    }
}

/// <summary>
/// a screen, one of the four definition kinds, written only where the default from the model is not good enough. Key <c>module.model.screen</c>, or
/// <c>module.screen</c> for a module screen. It arranges the model's fields and owns nothing about the data. Here: <c>purpose</c> is list, detail, form,
/// dashboard or custom; Fields are named by slug (lookup paths allowed) and a property that belongs to the model is refused (<see cref="ScreenFields"/>); the
/// fields against the model are checked with the key by <c>ScreenFieldsCheck</c>.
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
        // design §3.1a: fields by slug only, nothing that belongs to the model; the fields against the model: ScreenFieldsCheck
        errors.AddRange(ScreenFields.Validate(root));
        // the screen's own texts (in fa and en) and where a form opens
        foreach (var label in new[] { "newLabel", "openLabel" })
            if (root[label] is { } text) DataSourceDefinitionKind.CheckLabel(text, "/" + label, errors);
        if (root["titles"] is JsonObject titles)
            foreach (var (mode, text) in titles)
            {
                if (mode is not ("create" or "edit")) errors.Unknown("/titles/" + mode, "titles has create and edit.");
                else DataSourceDefinitionKind.CheckLabel(text, "/titles/" + mode, errors);
            }
        else if (root["titles"] is not null) errors.WrongType("/titles", "titles is { create, edit }, each a text in fa and en.");
        errors.Expect(root["openIn"], n => IsOneOf(n, ScreenArrangement.OpenIns), "/openIn",
            "openIn is " + string.Join(" or ", ScreenArrangement.OpenIns) + ".");
        // where the derived save goes, and the buttons a derived list offers
        errors.Expect(root["afterSave"], n => IsOneOf(n, ScreenArrangement.AfterSaves), "/afterSave",
            "afterSave is " + string.Join(" or ", ScreenArrangement.AfterSaves) + ": where a save of the form goes.");
        errors.Expect(root["buttons"], n => IsListOf(n, ScreenArrangement.ButtonNames), "/buttons",
            "buttons is a list of " + string.Join(", ", ScreenArrangement.ButtonNames) + ": the buttons a list offers.");
        // the modes the form (derived or the screen's own) and the save offer ([] for none)
        errors.Expect(root["modes"], n => IsListOf(n, ScreenArrangement.ModeNames), "/modes",
            "modes is a list of " + string.Join(", ", ScreenArrangement.ModeNames)
                + ": the modes the form offers ([] for none); a mode left out is not offered at its address.");
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
