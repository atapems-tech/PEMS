using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The <c>record-type</c> definition kind (ADR-0017): <c>{ "titleField": "name", "fields": [ { "name": "code", "type": "text", "maxLength": 30, "required": true, "unique": true, "title": { "fa", "en" } } ],
/// "permissions": { "read", "create", "edit", "delete" }, "roles": { "read": [], "write": [] } }</c>.</summary>
public sealed class RecordTypeKind : IDefinitionKind
{
    public const int MaxFields = 200;
    public static readonly IReadOnlySet<string> FieldTypes = new HashSet<string>(StringComparer.Ordinal) { "text", "number", "decimal", "date", "datetime", "bool", "choice", "lookup", "user", "file", "status" };
    private static readonly CatalogInputs FieldProperties = CatalogInputs.Of("record-type.field");

    public string Key => "record-type";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A record type is an object.")];
        errors.ExpectOnly(root, CatalogInputs.Of("record-type"), "", "a property of a record type");
        if (root["fields"] is not JsonArray { Count: > 0 } fields)
        {
            errors.Required("/fields", "A record type has at least one field.");
            return errors;
        }
        if (fields.Count > MaxFields) errors.Add(new("/fields", "too-many", "Def_Err_Range", $"A record type has at most {MaxFields} fields."));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var model = Parse("record", root);
        for (var i = 0; i < fields.Count; i++)
            if (fields[i] is JsonObject field) CheckField(field, $"/fields/{i}", names, model, errors);
            else errors.WrongType($"/fields/{i}", "A field is an object.");
        if (fields.OfType<JsonObject>().Count(f => f["sortable"] is not null) > 1)   // SCRUM-1233
            errors.Duplicate("/fields", "At most one field has sortable (the default sort of the grid).");
        ValidateWriteRules(root, model, errors);   // SCRUM-1233
        // SCRUM-1003 (bilingual rule): a Persian text field {x}Fa has its English text field {x}, so every user-visible text of a record exists in fa and en
        for (var i = 0; i < fields.Count; i++)
            if (fields[i] is JsonObject f && Str(f["name"]) is { Length: > 2 } twin && twin.EndsWith("Fa", StringComparison.Ordinal) && Str(f["type"]) == "text"
                && !fields.OfType<JsonObject>().Any(o => Str(o["name"]) == twin[..^2] && Str(o["type"]) == "text"))
                errors.Add(new($"/fields/{i}/name", "missing-translation", "Def_Err_Translation", $"'{twin}' is the Persian twin of the text field '{twin[..^2]}', which is missing."));
        RecordRowAccess.Validate(root["rowAccess"], model, errors);   // SCRUM-1005
        RecordRules.Validate(root["rules"], model, errors);   // SCRUM-1007
        RecordSearch.Validate(root["search"], model, errors);   // SCRUM-1014
        RecordReminders.Validate(root["reminders"], model, errors);   // SCRUM-1210
        if (root["titleField"] is { } tf && (Str(tf) is not { } title || !names.Contains(title)))
            errors.UnknownField("/titleField", "titleField is one of the fields.");
        errors.Expect(root["permissions"], p => p is JsonObject, "/permissions", "permissions is an object { read, create, edit, delete }.");
        foreach (var (verb, permission) in root["permissions"] as JsonObject ?? [])
            if (!CatalogInputs.Of("record-type.permissions").Contains(verb) || Str(permission) is not { } named || !RecordSql.Permission.IsMatch(named))
                errors.Add(new($"/permissions/{verb}", "wrong-permission", "Def_Err_Type", "read, create, edit and delete each name a permission Module.Action."));
        errors.Expect(root["roles"], r => r is JsonObject, "/roles", "roles is an object { read: [], write: [] }.");
        foreach (var (verb, roles) in root["roles"] as JsonObject ?? [])
            if (!CatalogInputs.Of("record-type.roles").Contains(verb) || !IsTextList(roles))
                errors.WrongType($"/roles/{verb}", "roles.read and roles.write are lists of role names.");
        return errors;
    }

    /// <summary>One field: its name (it joins <paramref name="names"/>), its type and the properties of that type.</summary>
    private static void CheckField(JsonObject f, string at, HashSet<string> names, RecordType model, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(f, FieldProperties, at, "a property of a field");
        var name = Str(f["name"]);
        if (name is null || !RecordSql.FieldName.IsMatch(name))
            errors.InvalidName($"{at}/name", "A field name starts with a small letter and has letters and digits only (at most 64).");
        else if (RecordSql.IsReserved(name)) errors.Add(new($"{at}/name", "reserved", "Def_Err_Key", $"'{name}' is a system column of every record type."));
        else if (!names.Add(name)) errors.Duplicate($"{at}/name", $"The field '{name}' is declared twice (names are compared without case).");
        var type = Str(f["type"]);
        if (type is null || !FieldTypes.Contains(type))
        {
            errors.Add(new($"{at}/type", "unknown-type", "Def_Err_Type", $"type is one of: {string.Join(", ", FieldTypes)}."));
            return;
        }
        DataSourceDefinitionKind.CheckLabel(f["title"], $"{at}/title", errors);
        if (f["maxLength"] is { } length && (type != "text" || WholeNumber(length) is not (>= 1 and <= 4000)))
            errors.OutOfRange($"{at}/maxLength", "maxLength is a whole number from 1 to 4000, for a text field.");
        errors.Expect(f["multiline"], m => type == "text" && IsYesNo(m), $"{at}/multiline", "multiline is true or false, for a text field.");
        var (precision, scale) = (WholeNumber(f["precision"]) ?? 18, WholeNumber(f["scale"]) ?? 2);
        if ((f["precision"] is not null || f["scale"] is not null) && (type != "decimal" || precision is < 1 or > 38 || scale < 0 || scale > precision))
            errors.OutOfRange($"{at}/precision", "precision (1 to 38) and scale (0 to precision) are for a decimal field.");
        errors.Expect(f["required"], IsYesNo, $"{at}/required", "required is true or false.");
        ValidateUniqueField(f, at, errors);   // SCRUM-1284: shared with the model kind
        CheckSource(f, type, at, model, errors);
        ValidateNumbering(f, type, at, "compute", errors);   // SCRUM-1284: shared with the model kind
        RecordRollups.Validate(f, type, at, errors);   // SCRUM-35
        foreach (var bound in new[] { "min", "max" }) errors.Expect(f[bound], b => type is "number" or "decimal" && Number(b) is not null, $"{at}/{bound}", $"{bound} is a number, for a number or decimal field.");
        if (f["default"] is JsonValue d && name is not null && model.Field(name) is { } parsed && d.GetValueKind() != JsonValueKind.Null
            && Str(d) is not ("$now" or "$utcnow" or "$user") && EntityJson.Convert(parsed.ClrType, d) is EntityJson.NotConvertible)
            errors.WrongType($"{at}/default", "The default does not fit the type of the field.");
        errors.Expect(f["searchable"], IsYesNo, $"{at}/searchable", "searchable is true or false.");   // SCRUM-1233
        errors.Expect(f["sortable"], s => Str(s) is "asc" or "desc", $"{at}/sortable", "sortable is \"asc\" or \"desc\": the default sort of the grid.");
    }

    /// <summary>What the value of a field comes from: the target of a lookup, the list of a choice, the workflow of a status, or an expression (SCRUM-35).</summary>
    private static void CheckSource(JsonObject f, string type, string at, RecordType model, List<DefinitionFieldError> errors)
    {
        if (type == "lookup" && (Str(f["target"]) is not { } target || !RecordSql.IsTypeKey(target)))
            errors.Required($"{at}/target", "A lookup field names the record type or model (module.model) it points to (target).");
        errors.Expect(f["target"], _ => type == "lookup", $"{at}/target", "target is for a lookup field.");
        if (type == "choice" && Str(f["list"]) is not { Length: > 0 and <= 80 })
            errors.Required($"{at}/list", "A choice field names its value list (list).");
        errors.Expect(f["list"], _ => type == "choice", $"{at}/list", "list is for a choice field.");
        errors.Expect(f["workflow"], w => type == "status" && Str(w) is not null, $"{at}/workflow", "workflow is the key of a workflow, for a status field.");
        if (f["compute"] is { } compute)
        {
            if (type is "lookup" or "file" or "status" or "user") errors.WrongType($"{at}/compute", "compute is for a text, number, decimal, date, datetime, bool or choice field.");
            else if (Str(compute) is not { } source || !ExpressionCompiler.TryCompile(source, out _, out _, RecordComputed.Roots))
                errors.Add(new($"{at}/compute", "invalid-expression", "Def_Err_Type", $"compute is an expression over values and settings: {(Str(compute) is null ? "a text" : "it does not compile")}."));
            else if (ComputedSettings.Asked(source) && f["settings"] is null)
                errors.Required($"{at}/settings", "The computed field reads settings, so it names the settings record type (settings).");
        }
        // SCRUM-1027: the settings record type of a computed field
        errors.Expect(f["settings"], _ => f["compute"] is not null, $"{at}/settings", "settings is for a computed field.");
        if (f["settings"] is { } settings) ComputedSettings.Check(settings, $"{at}/settings", model.Fields.Select(x => x.Name), errors);
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root || root["fields"] is not JsonArray fields) return [];
        var refs = new List<DefinitionRef>();
        foreach (var f in fields.OfType<JsonObject>())
        {
            // SCRUM-1302 (G-LK): a model target
            if (Str(f["target"]) is { } target) refs.Add(new(RecordSql.IsModel(target) ? SlugKinds.Model : "record-type", target, "lookup"));
            if (Str(f["workflow"]) is { } workflow) refs.Add(new("workflow", workflow, "status"));
            if (Str(f["list"]) is { } list) refs.Add(new("reference-data", list, "choice"));
        }
        return refs.Distinct().ToList();
    }

    /// <summary>The record type of a valid payload.</summary>
    public static RecordType Parse(string key, string payloadJson) => Parse(key, JsonNode.Parse(payloadJson) as JsonObject ?? []);

    /// <summary>A field of the payload; null without a name or a type.</summary>
    private static RecordField? FieldOf(JsonObject f)
    {
        if (Str(f["name"]) is not { } name || Str(f["type"]) is not { } type) return null;
        return new RecordField(name, type, WholeNumber(f["maxLength"]), On(f["multiline"]), WholeNumber(f["precision"]) ?? 18, WholeNumber(f["scale"]) ?? 2, On(f["required"]), On(f["unique"]),
            Str(f["target"]), Str(f["list"]), Str(f["workflow"]), f["default"]?.DeepClone(), Number(f["min"]), Number(f["max"]))
        {
            Title = ModelFieldLines.TitleOf(name, f),
            Compute = Str(f["compute"]),
            ComputeSettings = ComputedSettings.Parse(f["settings"]),
            Numbering = Str(f["numbering"]),
            Rollup = RecordRollups.Parse(f["rollup"]),
            Searchable = On(f["searchable"]),
            Sortable = Str(f["sortable"]),
        };
    }

    private static RecordType Parse(string key, JsonObject root)
    {
        var fields = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().Select(FieldOf).OfType<RecordField>().ToList();
        var perms = root["permissions"] as JsonObject;
        var roles = root["roles"] as JsonObject;
        IReadOnlyCollection<string>? Roles(string k) => roles?[k] is JsonArray a ? a.Select(Str).OfType<string>().ToList() : null;
        string? Permission(string k) => Str(perms?[k]);
        return new RecordType(key, fields, Str(root["titleField"]), Permission("read"), Permission("create"), Permission("edit"), Permission("delete"), Roles("read"), Roles("write"))
        {
            RowAccess = RecordRowAccess.Parse(root["rowAccess"]),
            RowAccessDefaultAll = RecordRowAccess.DefaultAll(root["rowAccess"]),
            RowGrant = RecordRowAccess.ParseGrant(root["rowAccess"]),
            Rules = RecordRules.Parse(root["rules"]),
            Search = RecordSearch.Parse(root["search"], Str(root["titleField"])),
            Reminders = RecordReminders.Parse(root["reminders"]),
            ListPage = Str(root["listPage"]),
            UniqueRules = ParseUnique(root["unique"]),
            Defaults = root["defaults"]?.DeepClone() as JsonObject,   // SCRUM-1233
        };
    }

    /// <summary>SCRUM-1233: listPage is a path of this site; unique and defaults have the shape of an action's and name fields of the record type.</summary>
    private static void ValidateWriteRules(JsonObject root, RecordType model, List<DefinitionFieldError> errors)
    {
        ValidateListPage(root, errors);
        errors.Expect(root["defaults"], d => d is JsonObject, "/defaults", "defaults is an object: field to value.");
        foreach (var (name, _) in root["defaults"] as JsonObject ?? [])
            if (RecordFields.Of(model, name) is null) errors.UnknownField("/defaults", $"'{name}' is not a field of the record type.");
        ValidateUnique(root["unique"], model, errors);
    }

    /// <summary>SCRUM-1420: the same for a model.</summary>
    internal static void ValidateListPage(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root["listPage"] is { } page && !IsLocalPath(page))
            errors.Add(new("/listPage", "invalid-redirect", "Def_Err_Redirect", Both("listPage is a path of this site.", "listPage یک مسیر همین سایت است.")));
    }

    /// <summary>
    /// SCRUM-1233: the unique rules of a record type, <c>[ { fields, message, ignoreEmpty, whenChanged, where } ]</c>, each over fields (system columns included) of <paramref name="type"/>. SCRUM-1284: the model
    /// kind checks its root <c>unique</c> with the same rule, and a message names a model or a record type, in en and fa.
    /// </summary>
    internal static void ValidateUnique(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        var (en, fa) = type.IsModel ? ("model", "مدل") : ("record type", "نوع رکورد");
        if (node is not JsonArray unique) { errors.WrongType("/unique", Both("unique is a list of rules.", "unique فهرستی از قاعده‌هاست.")); return; }
        for (var i = 0; i < unique.Count; i++)
        {
            if (unique[i] is not JsonObject rule || EntityJson.Names(rule["fields"]).Count == 0)
            {
                errors.WrongType($"/unique/{i}", Both("A unique rule is { fields, message, ignoreEmpty, whenChanged, where }, with one field or more.", "قاعده‌ی یکتایی { fields, message, ignoreEmpty, whenChanged, where } است، با یک فیلد یا بیشتر."));
                continue;
            }
            foreach (var n in EntityJson.Names(rule["fields"]))
                if (RecordFields.Of(type, n) is null) errors.UnknownField($"/unique/{i}/fields", Both($"'{n}' is not a field of the {en}.", $"«{n}» فیلدی از این {fa} نیست."));
            errors.Expect(rule["where"], w => w is JsonObject, $"/unique/{i}/where", Both("where is an object: field to value.", "where یک شیء است: فیلد به مقدار."));
            if (rule["message"] is { } msg) RefusalTexts.Check(msg, $"/unique/{i}/message", ["values"], errors);
            errors.Expect(rule["ignoreEmpty"], IsYesNo, $"/unique/{i}/ignoreEmpty", Both("ignoreEmpty is true or false.", "ignoreEmpty درست یا نادرست است."));
            errors.Expect(rule["whenChanged"], IsYesNo, $"/unique/{i}/whenChanged", Both("whenChanged is true or false.", "whenChanged درست یا نادرست است."));
            // SCRUM-1250 (wave 2, P22): (A, B) is the same pair as (B, A)
            if (rule["symmetric"] is { } sym && (!IsYesNo(sym) || EntityJson.Names(rule["fields"]).Count != 2))
                errors.Add(new($"/unique/{i}/symmetric", "wrong-fields", "Def_Err_Type", Both("symmetric is true or false, on a rule of exactly two fields.", "symmetric درست یا نادرست است، روی قاعده‌ای با دقیقاً دو فیلد.")));
        }
    }

    /// <summary>SCRUM-1284: a field's own <c>unique</c> (one field, empty values not compared) is true or false; the record type and the model kind check it alike.</summary>
    internal static void ValidateUniqueField(JsonObject field, string at, List<DefinitionFieldError> errors)
    {
        errors.Expect(field["unique"], IsYesNo, $"{at}/unique", Both("unique is true or false.", "unique درست یا نادرست است."));
    }

    /// <summary>The unique rules as the engine reads them (<see cref="RecordType.UniqueRules"/>): every rule object, copied. SCRUM-1284: a model's root <c>unique</c> too.</summary>
    internal static IReadOnlyList<JsonObject>? ParseUnique(JsonNode? node) => (node as JsonArray)?.OfType<JsonObject>().Select(r => (JsonObject)r.DeepClone()).ToList();

    /// <summary>
    /// SCRUM-35: a numbered field is a text field with a <see cref="RecordNumbering.Pattern"/>, and is not also worked out by an expression (<paramref name="computedBy"/>: a record type's
    /// <c>compute</c>, a model's <c>formula</c>). SCRUM-1284: shared with the model kind.
    /// </summary>
    internal static void ValidateNumbering(JsonObject field, string? type, string at, string computedBy, List<DefinitionFieldError> errors, bool tokens = false)
    {
        if (field["numbering"] is not { } numbering) return;
        // SCRUM-1250 (wave 2, P11): a model's pattern may also be a composed one (NumberTokens: {counter:..}, {tail:..}, {code:..}, {field:x:int}), checked against the fields by the model kind
        var pattern = Str(numbering);
        var fits = pattern is not null && (tokens ? RecordNumbering.ModelPattern.IsMatch(pattern) || RecordNumbers.IsComposed(pattern) : RecordNumbering.Pattern.IsMatch(pattern));
        if (type != "text" || !fits)
            errors.Add(new($"{at}/numbering", "invalid-pattern", "Def_Err_Pattern", Both("numbering is for a text field: fixed letters, digits and - / . _ with {yyyy} {jyyyy} {mm} {jmm}, ending with {seq:N} (N 1 to 9).", "numbering برای فیلد متنی است: حرف، رقم و - / . _ ثابت با {yyyy} {jyyyy} {mm} {jmm}، و در پایان {seq:N} (N از 1 تا 9).")));
        else if (field[computedBy] is not null) errors.Overlap($"{at}/numbering", Both("A field is computed or numbered, not both.", "یک فیلد یا محاسبه می‌شود یا شماره می‌گیرد، نه هر دو."));
    }

    /// <summary>SCRUM-1284: a definition message in en and then fa (every user-visible text is in both).</summary>
}

/// <summary>
/// The record types of the database (published definitions), read through the definition store (cached there and refreshed by its stamp). SCRUM-1258: a key that is the slug address of a model
/// (<c>m.x</c>) is the published <c>model</c> of that key, read by the same engine (<see cref="ModelRecords"/>); <see cref="AllAsync"/> stays the record types of schema <c>mod</c>.
/// SCRUM-1313: the old key of a record type converted to a model (its <c>legacy.recordType</c>) is that model (<see cref="ConvertedKeys"/>).
/// </summary>
public sealed class RecordTypeRegistry(IDefinitionStore store)
{
    public async Task<RecordType?> GetAsync(string? key, CancellationToken ct)
    {
        if (RecordSql.IsModelKey(key, out var module, out var model))
        {
            var definition = await store.GetPublishedAsync(SlugKinds.Model, key!, "core", ct);
            if (definition is null) return null;
            var title = definition.TitleJson is { } json ? JsonSerializer.Deserialize<TranslatableText>(json, PemsJson.Options) : null;
            return ModelRecords.Parse(module, model, definition.PayloadJson) with { Title = title };
        }
        if (key is null || !RecordSql.TypeKey.IsMatch(key)) return null;
        var published = await store.GetPublishedAsync("record-type", key, "core", ct);
        if (published is not null) return RecordTypeKind.Parse(key, published.PayloadJson);
        // SCRUM-1313: a record type converted to a model keeps answering by its old key: the model whose legacy.recordType it is (only when no record type of that key is published)
        return await ConvertedKeys.ModelOfRecordTypeAsync(store, key, ct) is { } converted && RecordSql.IsModelKey(converted.Key, out var convertedModule, out var convertedModel)
            ? ModelRecords.Parse(convertedModule, convertedModel, converted.PayloadJson) : null;
    }

    public async Task<IReadOnlyList<RecordType>> AllAsync(CancellationToken ct)
        => (await store.ListPublishedAsync("record-type", "core", ct)).Where(d => RecordSql.TypeKey.IsMatch(d.Key)).Select(d => RecordTypeKind.Parse(d.Key, d.PayloadJson)).ToList();

    /// <summary>SCRUM-1258: every published model of the redesign (key <c>m.x</c>) as the engine reads it; the admin module's own models included.</summary>
    public async Task<IReadOnlyList<RecordType>> ModelsAsync(CancellationToken ct)
        => (await store.ListPublishedAsync(SlugKinds.Model, "core", ct))
            .Select(d => RecordSql.IsModelKey(d.Key, out var m, out var x) ? ModelRecords.Parse(m, x, d.PayloadJson) : null).OfType<RecordType>().ToList();
}
