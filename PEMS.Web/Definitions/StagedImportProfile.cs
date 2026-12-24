using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1305 (E2-A, IA3): the import profile, which is the parameters of the <c>record.import.stage</c> action (G2). Its v2 properties are checked here at load, each at its pointer.
/// The other staged-import actions name it with <c>"profile": "&lt;the stage action's key&gt;"</c> and read it from the published stage action (<see cref="OfAsync"/>); a batch staged
/// without a profile (its <c>profileKey</c> is the target type's key, every AVL batch) keeps the action's own parameters (<see cref="ForBatch"/>).
/// </summary>
public static class StagedImportProfile
{
    /// <summary>The v2 properties of the stage action.</summary>
    public static readonly CatalogInputs Properties = CatalogInputs.Of("import.profile");   // SCRUM-1362: declared in the definition catalog

    /// <summary>The parameters an action keeps as its own when it reads a profile: what it works on and where it goes.</summary>
    public static readonly IReadOnlyCollection<string> OwnProperties = ["recordType", "batchField", "redirect", "profile"];

    /// <summary>A profile key or a step name: lowercase slugs, optionally joined by dots (the rule of named functions).</summary>
    public static readonly Regex KeyRule = new(@"^[a-z][a-z0-9]*(-[a-z0-9]+)*(\.[a-z][a-z0-9]*(-[a-z0-9]+)*){0,3}$", RegexOptions.Compiled);

    public static TranslatableText NotAvailable => Msg("The import profile is not available.", "پروفایل ایمپورت در دسترس نیست.");
    public static TranslatableText DifferentImport => Msg("This batch belongs to a different import.", "این دسته متعلق به ایمپورت دیگری است.");

    private static readonly IReadOnlyCollection<string> SheetModes = ["all", "first", "named", "most-rows"];
    private static readonly Regex PropertyName = new("^[A-Za-z][A-Za-z0-9-]{0,63}$", RegexOptions.Compiled);
    private static readonly IReadOnlyCollection<string> MatchWays = ["code", "name", "aliases", "import-aliases", "loose"];
    private static readonly IReadOnlyCollection<string> Hooks = ["parse", "validate", "commit"];

    /// <summary>The <c>profileKey</c> a stage writes on its batch: its <c>profile</c> (its own action key) when given, else the target type's key, as before.</summary>
    public static string BatchKey(JsonObject stage, string targetKey) => EntityJson.Str(stage["profile"]) ?? targetKey;

    /// <summary>The permission the profile names for <paramref name="verb"/> (<c>permissions.{verb}</c>), or null.</summary>
    public static string? Permission(JsonObject? profile, string verb) => EntityJson.Str((profile?["permissions"] as JsonObject)?[verb]) is { Length: > 0 } p ? p : null;

    /// <summary>
    /// The profile an action runs with: its own parameters when it names no <c>profile</c>; else the parameters of the published stage action of that key, which must be a
    /// <c>record.import.stage</c> action for the same <c>recordType</c> (else <see cref="NotAvailable"/>).
    /// </summary>
    public static async Task<(JsonObject? Profile, TranslatableText? Refusal)> OfAsync(IDefinitionStore store, JsonObject own, CancellationToken ct)
    {
        if (EntityJson.Str(own["profile"]) is not { } key) return (own, null);
        var published = await store.GetPublishedAsync("action", key, "core", ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root
            || EntityJson.Str(root["handler"]) != StagedImportStageAction.HandlerKey || root["parameters"] is not JsonObject stage
            || !string.Equals(EntityJson.Str(stage["recordType"]), EntityJson.Str(own["recordType"]), StringComparison.Ordinal))
            return (null, NotAvailable);
        return (stage, null);
    }

    /// <summary>
    /// The parameters a run uses for a batch: the action's own when the batch's <c>profileKey</c> is the target type's key (an old batch, or one staged without a profile);
    /// the profile with the action's <see cref="OwnProperties"/> over it when the batch was staged with the profile the action names; else <see cref="DifferentImport"/>.
    /// </summary>
    public static (JsonObject? Parameters, TranslatableText? Refusal) ForBatch(JsonObject own, JsonObject? profile, string? batchProfileKey, string targetKey)
    {
        if (string.Equals(batchProfileKey, targetKey, StringComparison.Ordinal)) return (own, null);
        if (EntityJson.Str(own["profile"]) is not { } key || !string.Equals(batchProfileKey, key, StringComparison.Ordinal) || profile is null) return (null, DifferentImport);
        var merged = (JsonObject)profile.DeepClone();
        foreach (var name in OwnProperties)
            if (own[name] is { } value) merged[name] = value.DeepClone();
        return (merged, null);
    }

    /// <summary><c>profile</c> of the commit, discard, reject, template and errors actions: the key of a stage action.</summary>
    public static void CheckProfileKey(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters["profile"] is { } node && (EntityJson.Str(node) is not { } key || !KeyRule.IsMatch(key)))
            errors.Add(new("/profile", "invalid-name", "Def_Err_Key", "profile is the key of the record.import.stage action that holds the import profile."));
    }

    /// <summary><c>columns</c>: source header (or 1-based number) to field (AVL), or field to a list of header aliases, or field to a 1-based column number.</summary>
    public static void CheckColumns(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject cols || cols.Count == 0)
        {
            errors.Required("/columns", "columns maps source column header (or 1-based index) to target record field, or a field to its header aliases or 1-based index.");
            return;
        }
        foreach (var (key, value) in cols)
        {
            var at = "/columns/" + key;
            switch (value)
            {
                case JsonValue v when EntityJson.Str(v) is { } field:
                    RecordFields.CheckNames([field], at, errors);
                    break;
                case JsonValue v when v.TryGetValue<int>(out var index):
                    RecordFields.CheckNames([key], at, errors);
                    if (index < 1) errors.OutOfRange(at, "A column number starts at 1.");
                    break;
                case JsonArray aliases:
                    RecordFields.CheckNames([key], at, errors);
                    if (aliases.Count == 0 || aliases.Any(a => string.IsNullOrWhiteSpace(EntityJson.Str(a)))) errors.WrongType(at, "A field's aliases are a list of header texts.");
                    break;
                default:
                    errors.WrongType(at, "A column is a field name, a list of header aliases or a 1-based column number.");
                    break;
            }
        }
    }

    /// <summary><c>identityKey</c>: field names, <c>{ "date": field }</c> (the date only) or <c>{ "coalesce": [fields] }</c> (the first with a value).</summary>
    public static void CheckIdentityKey(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray parts)
        {
            errors.WrongType("/identityKey", "identityKey is a list.");
            return;
        }
        for (var i = 0; i < parts.Count; i++)
        {
            var at = $"/identityKey/{i}";
            switch (parts[i])
            {
                case JsonObject o when o.Count == 1 && EntityJson.Str(o["date"]) is { } date:
                    RecordFields.CheckNames([date], at, errors);
                    break;
                case JsonObject o when o.Count == 1 && o["coalesce"] is JsonArray { Count: > 0 } coalesce:
                    RecordFields.CheckNames(EntityJson.Names(coalesce), at, errors);
                    break;
                case JsonValue v when EntityJson.Str(v) is { } name:
                    RecordFields.CheckNames([name], at, errors);
                    break;
                default:
                    errors.WrongType(at, "A part of identityKey is a field name, { \"date\": field } or { \"coalesce\": [fields] }.");
                    break;
            }
        }
    }

    /// <summary>The v2 properties of the stage action, each refused at its pointer.</summary>
    public static void Validate(JsonObject p, List<DefinitionFieldError> errors)
    {
        CheckProfileKey(p, errors);
        CheckSheets(p["sheets"], errors);
        CheckHeader(p["header"], errors);
        CheckSkipRow(p["skipRowWhen"], errors);
        errors.ExpectOptionalField(p["sheetField"], "/sheetField");
        CheckLookups(p["lookups"], errors);
        errors.Expect(p["values"], v => v is JsonObject o && o.All(x => IsTextMap(x.Value)), "/values", "values maps a field to { old text: new text }; the old text * stands for every other text.");
        StagedImportGroups.Validate(p["groups"], errors);
        foreach (var (name, node) in p["groups"] as JsonObject ?? [])
            if (node is JsonObject group) CheckGroup(group, "/groups/" + name, errors);
        errors.ExpectOptionalFields(p["lenient"], "/lenient");
        CheckDerive(p["derive"], errors);
        CheckSplit(p["split"], errors);
        CheckExisting(p["existing"], errors);
        errors.Expect(p["existingFirst"], IsYesNo, "/existingFirst", "existingFirst is true or false.");
        errors.Expect(p["inFileDuplicate"], v => EntityJson.Str(v) is "warn" or "error" or StagedImportUse.Mode, "/inFileDuplicate", "inFileDuplicate is warn, error or use.");
        errors.ExpectOptionalFields(p["conflictOn"], "/conflictOn");
        CheckCommit(p["commit"], errors);
        CheckHooks(p["hooks"], errors);
        CheckPermissions(p["permissions"], errors);
        errors.Expect(p["template"], v => v is JsonObject t && t["example"] is null or JsonObject && t["order"] is null or JsonArray, "/template", "template is { example: { field: value } }.");
        errors.Expect(p["statuses"], IsTextMap, "/statuses", "statuses maps an outcome to its status text.");
        errors.Expect(p["actions"], IsTextMap, "/actions", "actions maps an outcome to its action text.");
        StagedImportTextRows.Validate(p["textRows"], errors);   // SCRUM-1086
        StagedImportRelations.Validate(p, errors);   // SCRUM-1111 (ERP finish B3): refuse, groups.cells/existing/uniqueRows, permissions.roles, template.references
        StagedImportUse.Validate(p, errors);   // SCRUM-1250 (ERP round 1): existing.match, post, taken, cells, sheets.nameFrom, codeNormalizer
        errors.Expect(p["invalidFirst"], IsYesNo, "/invalidFirst", "invalidFirst is true or false.");
        StagedImportRuns.Validate(p, errors);   // SCRUM-1350 (e13): find, rules, check, commit.action
        StagedImportFill.Validate(p, errors);   // SCRUM-1350 (ERP round 1): fill, and parentCode of a lookup
    }

    private static void CheckSheets(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject sheets || !SheetModes.Contains(EntityJson.Str(sheets["mode"]) ?? "first"))
        {
            errors.WrongType("/sheets/mode", "sheets.mode is all, first, named or most-rows.");
            return;
        }
        if (EntityJson.Str(sheets["mode"]) == "named" && string.IsNullOrWhiteSpace(EntityJson.Str(sheets["name"]))) errors.Required("/sheets/name", "A named sheet needs its name.");
        errors.Expect(sheets["skip"], IsTextList, "/sheets/skip", "sheets.skip is a list of words.");
        errors.Expect(sheets["prefer"], IsTextList, "/sheets/prefer", "sheets.prefer is a list of words.");
        foreach (var name in CatalogInputs.Of("import.profile.sheets").Unknown(sheets)) errors.Unknown("/sheets/" + name, $"'{name}' is not a property of sheets.");
    }

    private static void CheckHeader(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject header)
        {
            errors.WrongType("/header", "header is { row } or { detect }, with missing and required.");
            return;
        }
        errors.ExpectRange(header["row"], 0, 50, "/header/row", "header.row is between 0 and 50.");
        if (header["detect"] is JsonObject detect)
        {
            errors.ExpectRange(detect["scan"], 1, 50, "/header/detect/scan", "header.detect.scan is between 1 and 50.");
            if (detect["keys"] is not JsonArray { Count: > 0 } keys || !IsTextList(keys)) errors.Required("/header/detect/keys", "header.detect.keys lists the key words of the header row.");
            errors.Expect(detect["match"], v => EntityJson.Str(v) is "contains" or "equals", "/header/detect/match", "header.detect.match is contains or equals.");
        }
        else if (header["detect"] is not null) errors.WrongType("/header/detect", "header.detect is { scan, keys, match }.");
        errors.Expect(header["missing"], v => EntityJson.Str(v) is "skip-sheet" or "refuse", "/header/missing", "header.missing is skip-sheet or refuse.");
        errors.ExpectOptionalFields(header["required"], "/header/required");
    }

    private static void CheckSkipRow(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject skip) errors.WrongType("/skipRowWhen", "skipRowWhen is { \"blank\": field } or { \"allBlank\": [fields] }.");
        else if (skip["allBlank"] is not { } allBlank) errors.ExpectField(skip["blank"], "/skipRowWhen/blank");
        else if (allBlank is JsonArray { Count: > 0 } && skip.Count == 1) RecordFields.CheckNames(EntityJson.Names(allBlank), "/skipRowWhen/allBlank", errors);
        else errors.WrongType("/skipRowWhen/allBlank", "allBlank is a list of fields, alone in skipRowWhen.");
    }

    private static void CheckLookups(JsonNode? node, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, v => v is JsonObject, "/lookups", "lookups maps a lookup field to { match, missing, within, code, name, aliases, parent }.");
        foreach (var (field, spec) in node as JsonObject ?? [])
        {
            var at = "/lookups/" + field;
            RecordFields.CheckNames([field], at, errors);
            if (spec is JsonObject lookup) CheckLookup(lookup, at, errors);
            else errors.WrongType(at, "A lookup is { match, missing, within, code, name, aliases, parent }.");
        }
    }

    private static void CheckLookup(JsonObject lookup, string at, List<DefinitionFieldError> errors)
    {
        errors.Expect(lookup["match"], v => v is JsonArray && EntityJson.Names(v).All(MatchWays.Contains), at + "/match", "match lists code, name and aliases.");
        errors.Expect(lookup["missing"], v => EntityJson.Str(v) is "error" or "warn" or "create" or "ignore" or StagedImportRelations.File, at + "/missing", "missing is error, warn, ignore, create or file.");
        errors.ExpectOptionalField(lookup["source"], at + "/source");
        if (EntityJson.Str(lookup["missing"]) == "create" && lookup["create"] is not JsonObject { Count: > 0 })
            errors.Required(at + "/create", "A lookup that creates a missing row names the properties to set (create.values).");
        errors.Expect(lookup["whenBlank"], v => !string.IsNullOrWhiteSpace(EntityJson.Str(v)), at + "/whenBlank", "whenBlank is the text used when the cell is empty.");
        errors.Expect(lookup["else"], v => EntityJson.Str(v) == "first", at + "/else", "else is first.");
        errors.Expect(lookup["scope"], IsTextMap, at + "/scope", "scope maps an entity property to a field of the row.");
        errors.ExpectOptionalField(lookup["within"], at + "/within");
        if (StagedImportConfirm.Problem(lookup["agree"]) is { } notAgree) errors.WrongType(at + "/agree", notAgree);
        // SCRUM-1250 (E1-b): code, name, aliases and parent of a lookup name a field of the list or, for a platform entity, a property of it (letters, digits, dash)
        foreach (var key in new[] { "code", "name", "aliases", "parent" })
            errors.Expect(lookup[key], v => EntityJson.Str(v) is { } name && PropertyName.IsMatch(name), at + "/" + key, key + " is a field of the list or a property of the entity.");
    }

    private static void CheckGroup(JsonObject group, string at, List<DefinitionFieldError> errors)
    {
        if (group["recordType"] is null)   // SCRUM-1250 (wave 2, MDR): a group without a record type is a bag of texts that its derive rules work out and its links write
        {
            if (group["links"] is not JsonArray { Count: > 0 }) errors.Required(at + "/links", "A group without a record type names the links that write its blocks.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(EntityJson.Str(group["recordType"]))) errors.Required(at + "/recordType", "A group names the record type its blocks become (recordType), or none and only links.");
            if (string.IsNullOrWhiteSpace(EntityJson.Str(group["link"]))) errors.Required(at + "/link", "A group names the field of the child that points to its row (link).");
        }
        errors.Expect(group["derive"], v => v is JsonArray rules && rules.All(x => x is JsonObject rule && !string.IsNullOrWhiteSpace(EntityJson.Str(rule["field"]))), at + "/derive",
            "derive is a list of { field, cases | join | copy | set }.");
        errors.Expect(group["replace"], IsYesNo, at + "/replace", "replace is true or false.");
        errors.Expect(group["fromRepeat"], IsYesNo, at + "/fromRepeat", "fromRepeat is true or false.");
        errors.Expect(group["lookups"], v => v is JsonObject, at + "/lookups", "lookups maps a field of the child to its lookup rules.");
        errors.Expect(group["links"], v => v is JsonArray links && links.All(x => x is JsonObject link && !string.IsNullOrWhiteSpace(EntityJson.Str(link["entity"])) && link["values"] is JsonObject), at + "/links",
            "links is a list of { entity, name, only, ifMade, when, unique, values, chain }.");
        errors.ExpectOptionalFields(group["lenient"], at + "/lenient");
    }

    private static void CheckDerive(JsonNode? node, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, v => v is JsonArray, "/derive", "derive is a list of rules.");
        var rules = node as JsonArray ?? [];
        for (var i = 0; i < rules.Count; i++)
        {
            var at = $"/derive/{i}";
            if (rules[i] is not JsonObject rule || EntityJson.Str(rule["field"]) is not { } field)
            {
                errors.WrongType(at, "A derive rule is { field, group, from, pick, order, keep } or { field, from, cases, blank, else } or { field, copy }.");
                continue;
            }
            RecordFields.CheckNames([field], at + "/field", errors);
            if (new[] { "group", "cases", "copy", "set", "fromSheet" }.Count(k => rule[k] is not null) != 1) errors.WrongType(at, "A derive rule names exactly one of group, cases, copy, set and fromSheet.");
            errors.ExpectOptionalField(rule["whenField"], at + "/whenField");
            errors.Expect(rule["pick"], v => EntityJson.Str(v) is "latest" or "last-filled", at + "/pick", "pick is latest or last-filled.");
            errors.Expect(rule["cases"], IsTextMap, at + "/cases", "cases maps a text to its result.");
        }
    }

    private static void CheckSplit(JsonNode? node, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, v => v is JsonObject, "/split", "split is { field, separators, parent, link }.");
        if (node is not JsonObject split) return;
        errors.ExpectField(split["field"], "/split/field");
        errors.Expect(split["separators"], IsTextList, "/split/separators", "separators is a list of texts.");
        errors.Expect(split["parent"], IsTextMap, "/split/parent", "parent maps a field to a template.");
        errors.ExpectOptionalField(split["link"], "/split/link");
    }

    private static void CheckExisting(JsonNode? node, List<DefinitionFieldError> errors)
    {
        var existing = node as JsonObject;
        errors.Expect(node, v => EntityJson.Str(existing is null ? v : existing["mode"]) is { } mode && StagedImportClassifier.Modes.All.Contains(mode), "/existing",
            "existing is skip, update, fill-blanks, confirm, use or never, or { mode, keepWhenBlank, match }.");
        errors.ExpectOptionalFields(existing?["keepWhenBlank"], "/existing/keepWhenBlank");
        errors.Expect(existing?["skipWhen"], v => v is JsonObject o && o.All(x => x.Value is not null), "/existing/skipWhen", "skipWhen maps a field of the existing row to the value that leaves it as it is.");
    }

    private static void CheckCommit(JsonNode? node, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, v => v is JsonObject, "/commit", "commit is { mode, groupBy, parentKey, partial, auto, flush }.");
        if (node is not JsonObject commit) return;
        errors.Expect(commit["mode"], v => StagedImportCommit.Modes.Contains(EntityJson.Str(v) ?? ""), "/commit/mode", "commit.mode is rows, all-or-nothing or group.");
        if (EntityJson.Str(commit["mode"]) == StagedImportCommit.Group && commit["groupBy"] is null) errors.Required("/commit/groupBy", "A group commit names the field it groups by.");
        errors.ExpectOptionalField(commit["groupBy"], "/commit/groupBy");
        errors.ExpectOptionalField(commit["parentKey"], "/commit/parentKey");
        errors.Expect(commit["partial"], IsYesNo, "/commit/partial", "partial is true or false.");
        errors.Expect(commit["auto"], IsYesNo, "/commit/auto", "auto is true or false.");
        errors.ExpectRange(commit["flush"], 1, 10000, "/commit/flush", "flush is between 1 and 10000 rows.");
        foreach (var name in CatalogInputs.Of("import.profile.commit").Unknown(commit)) errors.Unknown("/commit/" + name, $"'{name}' is not a property of commit.");
    }

    private static void CheckHooks(JsonNode? node, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, v => v is JsonObject, "/hooks", "hooks is { parse, validate, commit }, each the name of an import step.");
        foreach (var (hook, step) in node as JsonObject ?? [])
            if (!Hooks.Contains(hook)) errors.Unknown("/hooks/" + hook, $"'{hook}' is not a hook: parse, validate or commit.");
            else if (EntityJson.Str(step) is not { } name || !KeyRule.IsMatch(name))
                errors.Add(new("/hooks/" + hook, "invalid-name", "Def_Err_Key", "A hook names an import step (lowercase slugs joined by dots, for example mrs.post-inventory)."));
    }

    private static void CheckPermissions(JsonNode? node, List<DefinitionFieldError> errors)
    {
        errors.Expect(node, v => v is JsonObject, "/permissions", "permissions is { stage, commit, discard, reject, read }, each a permission name.");
        foreach (var (verb, permission) in node as JsonObject ?? [])
            if (verb == "roles") continue;   // SCRUM-1111: checked by StagedImportRelations.Validate
            else if (!StagedImportGate.Verbs.Contains(verb)) errors.Unknown("/permissions/" + verb, $"'{verb}' is not a verb: stage, commit, discard, reject or read.");
            else if (EntityJson.Str(permission) is not { Length: > 0 } name || name.Any(char.IsWhiteSpace)) errors.WrongType("/permissions/" + verb, "A permission is a permission name.");
    }
}
