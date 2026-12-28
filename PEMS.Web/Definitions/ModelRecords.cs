using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>A published <c>model</c> as the record engine reads it.</summary>
public static class ModelRecords
{
    /// <summary>The permission of a model: <c>m.x.read</c>, <c>m.x.write</c>, <c>m.x.delete</c> or <c>m.x.{transition}</c>.</summary>
    public static string Permission(string module, string model, string action) => Slug.Address(module, model, action);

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

    /// <summary>The save rule of a cascading lookup <paramref name="field"/> (a <see cref="RecordField.Filter"/>), checked by the record engine's
    /// <see cref="RecordRules.CheckAsync"/> like any rule.</summary>
    public static RecordRule FilterRule(RecordField field, IReadOnlyDictionary<string, JsonNode?> titles)
    {
        string Title(string slug, string language) => (titles.GetValueOrDefault(slug) is JsonObject t ? Str(t[language]) : null) ?? slug;
        var when = string.Join(" or ", field.Filter!.Select(e => $"lookups.{FilterLookup}['{e.Key}'] != values['{e.Value}']"));
        TranslatableText In(Func<string, string> words) => Msg(words("en"), words("fa"));
        var message = EngineJson("record.notOfChosen", In(l => Title(field.Name, l)),
            In(l => string.Join(Say(l == "fa", "list.comma"), field.Filter!.Values.Select(v => Title(v, l)))));
        return new RecordRule(when, message, field.Name, null,
            []) { Lookups = new Dictionary<string, string>(StringComparer.Ordinal) { [FilterLookup] = field.Name } };
    }

    private static IReadOnlyList<RecordRule>? WithFilterRules(IReadOnlyList<RecordRule>? rules, IReadOnlyList<RecordField> fields,
        IReadOnlyDictionary<string, JsonNode?> titles)
    {
        var filtered = fields.Where(f => f.Filter is { Count: > 0 }).ToList();
        if (filtered.Count == 0) return rules;
        return (rules ?? []).Concat(filtered.Select(f => FilterRule(f, titles))).ToList();
    }

    private static IReadOnlyList<RecordRule>? WithSingletonRule(IReadOnlyList<RecordRule>? rules, JsonObject root, string key)
        => ModelSingletons.IsSingleton(root) ? (rules ?? []).Append(ModelSingletons.Rule(key)).ToList() : rules;

    public static RecordType Parse(string module, string model, JsonObject root)
    {
        var key = Slug.Address(module, model);
        var (fields, titles) = Fields(root);
        var titleField = Str(root["titleField"]);
        if (titleField is not null && fields.All(f => f.Name != titleField) && !RecordSql.ModelSystemColumns.Contains(titleField, StringComparer.Ordinal))
            titleField = null;
        // The save rules, the global search and the daily reminders of a model; a hit and a reminder open the model's detail /m/x/{id} unless they say
        // otherwise or the page the model names as its detailPage
        var detailPage = Str(root["detailPage"]);
        var detail = detailPage ?? Address(module, model) + "/{id}";
        // a model deletes with its own permission m.x.delete, and limits the rows a role sees with rowAccess
        var rights = ModelRights.Of(root);   // create and edit may have their own permissions
        var named = ModelRights.NamedOf(root);   // or the model names them all
        var legacy = ModelLegacy.Parse(root["legacy"]);   // the record type it was converted from
        var everyone = ModelOpenAccess.Of(root);   // the verbs any signed-in user may use (no permission); field roles, row access and the flow still decide
        // delete opens only when listed
        string? Right(string verb) => everyone.Contains(verb) ? null : ModelRights.Permission(module, model, verb, rights, named);
        return FixedAccess.Apply(WithRowRights(new RecordType(key, fields, titleField, Right(ModelOpenAccess.Read), Right(ModelOpenAccess.Create),
            Right(ModelOpenAccess.Edit), Right(ModelOpenAccess.Delete), null, null)
        {
            Everyone = everyone,
            NamesPermissions = named.Count > 0,
            KeptKey = legacy?.RecordType ?? key,
            OldNames = (legacy?.Columns ?? new Dictionary<string, string>()).DistinctBy(c => c.Value)
                .ToDictionary(c => c.Value, c => c.Key, StringComparer.Ordinal),
            ListPage = Str(root["listPage"]),   // where the conventional actions of its old key lead (ActionConventions)
            Adopt = FieldChange.Adoption(root),
            Singleton = ModelSingletons.IsSingleton(root),
            DetailPage = detailPage,
            System = ModelSystemTables.IsSystem(root),
            // the rules of the cascading lookups after the model's own; A12: the singleton's
            Rules = WithSingletonRule(WithFilterRules(RecordRules.Parse(ParameterSettings.WithChoices(root["rules"], fields, key)), fields, titles), root, key),
            Search = RecordSearch.Parse(root["search"], titleField, detail),
            Reminders = RecordReminders.Parse(root["reminders"], detail),
            Follows = RecordFollows.Parse(root["follows"]),
            Index = RecordIndex.Parse(root["index"], fields),
            UniqueRules = ModelDefinitionKind.ParseUnique(root["unique"]),
        }, root), root);   // the roles of a fixed access
    }

    /// <summary>The model with what limits its rows and fields for a reader: row access, grants, gates and phases.</summary>
    private static RecordType WithRowRights(RecordType type, JsonObject root) => type with
    {
        RowAccess = RecordRowAccess.Parse(root["rowAccess"]),
        RowAccessDefaultAll = RecordRowAccess.DefaultAll(root["rowAccess"]),
        RowGrant = RecordRowAccess.ParseGrant(root["rowAccess"]),
        Grants = RecordFieldGrants.Parse(root[RecordFieldGrants.Property]),
        Gates = RecordGates.Parse(root["gates"], root["conditions"]),
        PhaseAccess = RecordPhaseAccess.Parse(root[RecordPhaseAccess.Property]),
    };

    /// <summary>The fields in use, and the title of each: the message of a filter rule names them.</summary>
    private static (List<RecordField> Fields, Dictionary<string, JsonNode?> Titles) Fields(JsonObject root)
    {
        var fields = new List<RecordField>();
        var titles = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var f in Objects(root["fields"]))
        {
            var slug = Str(f["slug"]);
            var type = Str(f["type"]) ?? "text";
            if (!Slug.IsValid(slug) || Slug.IsReserved(SlugKinds.Field, slug!) || On(f["retired"])
                || !ModelDefinitionKind.Types.Contains(type)) continue;
            if (titles.TryAdd(slug!, f["title"])) fields.Add(Field(slug!, type, f));
        }
        KeepOwnFilters(fields, titles.Keys);
        return (fields, titles);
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

    private static RecordField Field(string slug, string type, JsonObject f)
    {
        var (text, lookup, number, file) = (type == "text", type == "lookup", type is "number" or "decimal", type == RecordFiles.FileType);
        var html = text && RecordHtml.IsHtml(Str(f["format"]));
        var field = new RecordField(slug, type, WholeNumber(f["maxLength"]), On(f["multiline"]), WholeNumber(f["precision"]) ?? 18,
            WholeNumber(f["scale"]) ?? 2, On(f["required"]), On(f["unique"]), lookup ? Str(f["target"]) : null, type == "choice" ? Str(f["list"]) : null,
            f["default"]?.DeepClone(), Number(f["min"]), Number(f["max"]))
        {
            Title = ModelFieldLines.TitleOf(slug, f),
            Choices = ChoicesOf(f),
            Searchable = text,
            // A formula is worked out by the engine on every write and stored in the field's column, so it is listed, sorted and exported like any field
            Compute = ModelDefinitionKind.CanCompute(type) ? Str(f["formula"]) : null,
            ComputeSettings = Str(f["formula"]) is null ? null : ComputedSettings.Parse(f["settings"]),
            ReadRoles = Roles(f["read"]),
            WriteRoles = Roles(f["write"]),
            Rollup = RecordRollups.Parse(f["rollup"]),   // a total of the child rows of a model or record type, written by the engine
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
            Targets = ModelReferences.TargetsOf(f),
        };
        return text ? Numbered(field, f) : lookup ? LookedUp(field, f) : field;
    }

    private static List<RecordChoice>? ChoicesOf(JsonObject f)
        => (f["choices"] as JsonArray)?.OfType<JsonObject>().Where(c => IsSlug(c["slug"]))
            .Select(c => new RecordChoice(Str(c["slug"])!, Str((c["title"] as JsonObject)?["en"]),
                Str((c["title"] as JsonObject)?["fa"])) { Value = Str(c["value"]) ?? Str(c["slug"])! }).ToList();

    /// <summary>The lookup field with what its definition says of the row it points to.</summary>
    private static RecordField LookedUp(RecordField field, JsonObject f) => field with
    {
        RequireActive = On(f["requireActive"]),
        MustExist = (f["mustExist"] as JsonObject)?.DeepClone() as JsonObject,
        TargetLabel = Str(f["targetLabel"]),
        LabelByModel = ModelLabelWith.Of(f),
        TreeDepth = On(f["tree"]) ? WholeNumber(f["maxDepth"]) ?? RecordTrees.DefaultDepth : null,
        // a cascading lookup (target field to own field); that the own fields exist is checked by Parse
        Filter = (f["filter"] as JsonObject)?.Where(e => Slug.IsValid(e.Key) && IsSlug(e.Value) && Str(e.Value) != field.Name)
            .Take(ModelDefinitionKind.MaxFilters).ToDictionary(e => e.Key, e => Str(e.Value)!, StringComparer.Ordinal),
    };

    /// <summary>The text field with the numbering its definition gives.</summary>
    private static RecordField Numbered(RecordField field, JsonObject f)
    {
        var numbering = Str(f["numbering"]);
        var bySequence = numbering is not null && RecordNumbering.ModelPattern.IsMatch(numbering);
        return field with
        {
            // A numbered text field, filled inside the insert; a pattern that does not validate is never read, so the insert never works out a wrong prefix
            Numbering = bySequence || numbering is not null && RecordNumbers.IsComposed(numbering) ? numbering : null,   // with lookup tokens
            NumberingCases = f["numbering"] is not null ? FieldNormalize.NumberingCases(f["numberingWhen"]) : null,
            Scheme = RecordNumberScheme.Parse(f[RecordNumberScheme.Property]),
            NumberingScope = bySequence ? FieldNormalize.NumberingScope(f["numberingScope"]) : null,   // the sequence per value of these fields
        };
    }

    private static IReadOnlyCollection<string>? Roles(JsonNode? names)
        => (names as JsonArray)?.Select(Str).OfType<string>().Where(r => r.Length > 0).ToList() is { Count: > 0 } list ? list : null;
}
