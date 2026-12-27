using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// a published <c>model</c> as the record engine reads it. The key is <c>m.x</c>, the table <c>[m].[x]</c>, each field's name and column its slug; a retired
/// field is hidden (its column and data stay). The model owns its facts: type, size, required, default, range, choices and lookups (<c>target</c> is another
/// model <c>m.y</c>). Who may read is the permission <c>m.x.read</c>, who may write <c>m.x.write</c> (both checked as Resource.Action with the resource
/// <c>m.x</c>); a model names no table-wide roles. A field may name the roles that read (<c>read</c>) and write (<c>write</c>) it, and a <c>formula</c> the
/// engine works out on every write. A field may be <c>unique</c> or numbered (<c>numbering</c>), and the model may name <c>unique</c> rules over several
/// fields, as a record type.
/// </summary>
public static class ModelRecords
{
    /// <summary>The permission of a model: <c>m.x.read</c>, <c>m.x.write</c>, <c>m.x.delete</c> or <c>m.x.{transition}</c>.</summary>
    public static string Permission(string module, string model, string action) => Slug.Address(module, model, action);

    /// <summary>The address of the list of a model, <c>/m/x</c> (design §3.4d).</summary>
    public static string Address(string module, string model) => "/" + module + "/" + model;

    public static RecordType Parse(string module, string model, string payloadJson)
    {
        JsonObject root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject ?? []; }
        catch (JsonException) { root = []; }
        return Parse(module, model, root);
    }

    /// <summary>The name of the looked-up row in a filter rule (<c>lookups.f</c>).</summary>
    public const string FilterLookup = "f";

    /// <summary>
    /// the save rule of a cascading lookup <paramref name="field"/> (a <see cref="RecordField.Filter"/>), checked by the record engine's
    /// <see cref="RecordRules.CheckAsync"/> like any rule: it is broken when the row the lookup points to (<c>lookups.f</c>) holds another value in a target
    /// field than the record in its own field, and it is refused on the lookup's field. A missing looked-up row (no value, or the row is gone) does not apply
    /// here (<see cref="RecordRules.Broken"/>). <paramref name="titles"/> gives the field titles (fa, en).
    /// </summary>
    public static RecordRule FilterRule(RecordField field, IReadOnlyDictionary<string, JsonNode?> titles)
    {
        string Title(string slug, string language) => (titles.GetValueOrDefault(slug) is JsonObject t ? Str(t[language]) : null) ?? slug;
        var when = string.Join(" or ", field.Filter!.Select(e => $"lookups.{FilterLookup}['{e.Key}'] != values['{e.Value}']"));
        var message = new JsonObject
        {
            ["en"] = $"This {Title(field.Name, "en")} does not belong to the chosen {string.Join(", ", field.Filter!.Values.Select(v => Title(v, "en")))}.",
            ["fa"] = $"این {Title(field.Name, "fa")} به {string.Join("، ", field.Filter!.Values.Select(v => Title(v, "fa")))} انتخاب‌شده تعلق ندارد.",
        };
        return new RecordRule(when, message, field.Name, null,
            []) { Lookups = new Dictionary<string, string>(StringComparer.Ordinal) { [FilterLookup] = field.Name } };
    }

    /// <summary><paramref name="rules"/> (the model's own, kept as they are) and then one <see cref="FilterRule"/> per filtered lookup.</summary>
    private static IReadOnlyList<RecordRule>? WithFilterRules(IReadOnlyList<RecordRule>? rules, IReadOnlyList<RecordField> fields,
        IReadOnlyDictionary<string, JsonNode?> titles)
    {
        var filtered = fields.Where(f => f.Filter is { Count: > 0 }).ToList();
        if (filtered.Count == 0) return rules;
        return (rules ?? []).Concat(filtered.Select(f => FilterRule(f, titles))).ToList();
    }

    /// <summary>A singleton's counts rule after the others.</summary>
    private static IReadOnlyList<RecordRule>? WithSingletonRule(IReadOnlyList<RecordRule>? rules, JsonObject root, string key)
        => ModelSingletons.IsSingleton(root) ? (rules ?? []).Append(ModelSingletons.Rule(key)).ToList() : rules;

    public static RecordType Parse(string module, string model, JsonObject root)
    {
        var fields = new List<RecordField>();
        var titles = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);   // the field titles the message of a filter rule names
        foreach (var f in Objects(root["fields"]))
        {
            var slug = Str(f["slug"]);
            var type = Str(f["type"]) ?? "text";
            // a model's reference too
            if (!Slug.IsValid(slug) || Slug.IsReserved(SlugKinds.Field, slug!) || On(f["retired"])
                || !(RecordTypeKind.FieldTypes.Contains(type) || type == ModelReferences.Type)) continue;
            if (titles.TryAdd(slug!, f["title"])) fields.Add(Field(slug!, type, f));
        }
        KeepOwnFilters(fields, titles.Keys);
        var titleField = Str(root["titleField"]);
        if (titleField is not null && fields.All(f => f.Name != titleField) && !RecordSql.ModelSystemColumns.Contains(titleField, StringComparer.Ordinal))
            titleField = null;
        // the save rules, the global search and the daily reminders of a model, as a record type's; a hit and a reminder open the model's detail /m/x/{id}
        // unless they say otherwise or the page the model names as its detailPage
        var detailPage = Str(root["detailPage"]);
        var detail = detailPage ?? Address(module, model) + "/{id}";
        // a model deletes with its own permission m.x.delete, and limits the rows a role sees with rowAccess, as a record type does
        var rights = ModelRights.Of(root);   // create and edit may have their own permissions
        var named = ModelRights.NamedOf(root);   // or the model names them all
        var legacy = ModelLegacy.Parse(root["legacy"]);   // the record type it was converted from
        var everyone = ModelOpenAccess.Of(root);   // the verbs any signed-in user may use (no permission); field roles, row access and the flow still decide
        // delete opens only when listed
        string? Right(string verb) => everyone.Contains(verb) ? null : ModelRights.Permission(module, model, verb, rights, named);
        return FixedAccess.Apply(new RecordType(Slug.Address(module, model), fields, titleField, Right(ModelOpenAccess.Read), Right(ModelOpenAccess.Create),
            Right(ModelOpenAccess.Edit),
            Right(ModelOpenAccess.Delete), null, null)
        {
            Everyone = everyone,
            NamesPermissions = named.Count > 0,
            KeptKey = legacy?.RecordType ?? Slug.Address(module, model),
            OldNames = (legacy?.Columns ?? new Dictionary<string, string>()).DistinctBy(c => c.Value)
                .ToDictionary(c => c.Value, c => c.Key, StringComparer.Ordinal),
            ListPage = Str(root["listPage"]),   // where the conventional actions of its old key lead (ActionConventions)
            Module = module,
            Adopt = FieldChange.Adoption(root),
            Singleton = ModelSingletons.IsSingleton(root),
            DetailPage = detailPage,
            System = ModelSystemTables.IsSystem(root),
            RowAccess = RecordRowAccess.Parse(root["rowAccess"]),
            RowAccessDefaultAll = RecordRowAccess.DefaultAll(root["rowAccess"]),
            RowGrant = RecordRowAccess.ParseGrant(root["rowAccess"]),
            Grants = RecordFieldGrants.Parse(root[RecordFieldGrants.Property]),
            Gates = RecordGates.Parse(root["gates"], root["conditions"]),
            PhaseAccess = RecordPhaseAccess.Parse(root[RecordPhaseAccess.Property]),
            // the rules of the cascading lookups after the model's own; A12: the singleton's
            Rules = WithSingletonRule(WithFilterRules(RecordRules.Parse(ParameterSettings.WithChoices(root["rules"], fields, Slug.Address(module, model))),
                fields, titles), root, Slug.Address(module, model)),
            Search = RecordSearch.Parse(root["search"], titleField, detail),
            Reminders = RecordReminders.Parse(root["reminders"], detail),
            Follows = RecordFollows.Parse(root["follows"]),
            Index = RecordIndex.Parse(root["index"], fields),
            // the model's unique rules over several fields, read by the engine's unique check as a record type's
            UniqueRules = RecordTypeKind.ParseUnique(root["unique"]),
        }, root);   // the roles of a fixed access
    }

    /// <summary>A filter names own fields only (a draft that does not validate is never read), and an empty one is no filter.</summary>
    private static void KeepOwnFilters(List<RecordField> fields, ICollection<string> own)
    {
        for (var i = 0; i < fields.Count; i++)
            if (fields[i].Filter is { } filter)
            {
                var kept = filter.Where(e => own.Contains(e.Value)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
                fields[i] = fields[i] with { Filter = kept.Count == 0 ? null : kept };
            }
    }

    /// <summary>One field of a model; a property that is not for its type is left out.</summary>
    private static RecordField Field(string slug, string type, JsonObject f)
    {
        var (text, lookup, number, file) = (type == "text", type == "lookup", type is "number" or "decimal", type == RecordFiles.FileType);
        var html = text && RecordHtml.IsHtml(Str(f["format"]));
        var numbering = text ? Str(f["numbering"]) : null;
        var bySequence = numbering is not null && RecordNumbering.ModelPattern.IsMatch(numbering);
        return new RecordField(slug, type, WholeNumber(f["maxLength"]), On(f["multiline"]), WholeNumber(f["precision"]) ?? 18, WholeNumber(f["scale"]) ?? 2,
            // unique
            On(f["required"]), On(f["unique"]), lookup ? Str(f["target"]) : null, type == "choice" ? Str(f["list"])
                : null, null, f["default"]?.DeepClone(), Number(f["min"]), Number(f["max"]))
        {
            Title = ModelFieldLines.TitleOf(slug, f),
            Choices = (f["choices"] as JsonArray)?.OfType<JsonObject>().Where(c => IsSlug(c["slug"]))
                .Select(c => new RecordChoice(Str(c["slug"])!, Str((c["title"] as JsonObject)?["en"]),
                    Str((c["title"] as JsonObject)?["fa"])) { Value = Str(c["value"]) ?? Str(c["slug"])! }).ToList(),
            Searchable = text,
            // a formula is worked out by the engine on every write (as a record type's compute) and stored in the field's column, so it is listed, sorted and
            // exported like any field
            Compute = ModelDefinitionKind.CanCompute(type) ? Str(f["formula"]) : null,
            ComputeSettings = Str(f["formula"]) is null ? null : ComputedSettings.Parse(f["settings"]),
            ReadRoles = Roles(f["read"]),
            WriteRoles = Roles(f["write"]),
            Rollup = RecordRollups.Parse(f["rollup"]),   // a total of the child rows of a model or record type, written by the engine
            // a numbered text field, filled inside the insert as a record type's (RecordNumbering); a pattern that does not validate is never read, so the
            // insert never works out a wrong prefix
            Numbering = bySequence || numbering is not null && RecordNumbers.IsComposed(numbering) ? numbering : null,   // with lookup tokens
            NumberingCases = text && f["numbering"] is not null ? FieldNormalize.NumberingCases(f["numberingWhen"]) : null,
            Scheme = text ? RecordNumberScheme.Parse(f[RecordNumberScheme.Property]) : null,
            NumberingScope = bySequence ? FieldNormalize.NumberingScope(f["numberingScope"]) : null,   // the sequence per value of these fields
            // the field formats of stream E's components (rich text, file, rank)
            Format = html ? RecordHtml.Format : null,
            Images = html && On(f["images"]),
            Profile = file ? Str(f["profile"]) ?? RecordFiles.DefaultProfile : null,
            MaxFileMb = file ? RecordFiles.LimitOf(f) : null,
            Rank = type == "decimal" ? RecordRanks.Parse(f["rank"]) : null,
            TwinField = text && IsSlug(f["twin"]) ? Str(f["twin"]) : null,
            // P16 normalize and sanitize, P15 codec, P13 clamp and the next order number
            Normalize = text ? FieldNormalize.Parse(f["normalize"]) : null,
            Sanitize = text && Str(f["sanitize"]) == FieldNormalize.RichText ? FieldNormalize.RichText : null,
            Codec = text && FieldCodecs.Keys.Contains(Str(f["codec"]) ?? "", StringComparer.Ordinal) ? Str(f["codec"]) : null,
            ClampToRange = number && On(f["clampInsteadOfRefuse"]),
            DefaultForInvalid = On(f["defaultInsteadOfRefuse"]),
            NextScope = number ? FieldNormalize.NextScope(f["default"]) : null,
            RequireActive = lookup && On(f["requireActive"]),
            MustExist = lookup ? (f["mustExist"] as JsonObject)?.DeepClone() as JsonObject : null,
            TargetLabel = lookup ? Str(f["targetLabel"]) : null,
            LabelByModel = lookup && ModelLabelWith.Of(f),
            Targets = ModelReferences.TargetsOf(f),
            TreeDepth = lookup && On(f["tree"]) ? WholeNumber(f["maxDepth"]) ?? RecordTrees.DefaultDepth : null,
            // a cascading lookup (target field to own field); that the own fields exist is checked by Parse
            Filter = lookup && f["filter"] is JsonObject filter
                ? filter.Where(e => Slug.IsValid(e.Key) && IsSlug(e.Value) && Str(e.Value) != slug).Take(ModelDefinitionKind.MaxFilters)
                    .ToDictionary(e => e.Key, e => Str(e.Value)!, StringComparer.Ordinal)
                : null,
        };
    }

    private static IReadOnlyCollection<string>? Roles(JsonNode? names)
        => (names as JsonArray)?.Select(Str).OfType<string>().Where(r => r.Length > 0).ToList() is { Count: > 0 } list ? list : null;
}
