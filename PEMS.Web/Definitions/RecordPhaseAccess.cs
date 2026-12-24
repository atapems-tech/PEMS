using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1, e07): phase access of a model. A record goes through phases; each part of it (its child rows, a group of fields) is hidden, read only, editable or correctable
// in each phase, for the holders of a permission. One decision answers the page (which controls it shows) and every write (whether it is allowed), so the two cannot differ.
//   "access": { "phaseAccess": {
//     "status":   "status",                                           the field of the model that holds the status
//     "stage":    { "instanceKey": "Example|ExampleLife|{id}" },      the workflow instance of the record: its current stage names the phase (optional)
//     "phases":   [ { "key": "Draft", "title": { "fa": "..", "en": ".." }, "status": "New", "default": true }, { "key": "Active", "title": {}, "stage": "In work", "status": "Open" },
//                   { "key": "Ready", "title": {}, "stageStartsWith": "Ready" }, { "key": "Done", "title": {}, "status": "Done", "final": true } ],
//     "parts":    { "Lines": { "title": {}, "permission": "Example.Edit", "default": "read", "access": { "Draft": "edit", "Active": "correct" } } },
//     "correct":  { "permission": "Example.Correct" },
//     "flags":    { "canReopen": { "phases": ["Done"], "permission": "Example.Reopen" } },
//     "messages": { "hidden": { "code": "PartHidden", "text": { "fa": "..", "en": "{part} is not available ({phase})." } }, "final": {}, "read": {}, "permission": {}, "correctPermission": {},
//                   "reason": {}, "missing": {}, "noRecord": {} },
//     "log":      { "entity": "ExampleChangeLog", "map": { "ExampleId": "recordId", "Part": "part", "Code": "code" } },
//     "denial":   { "resource": "Example", "action": "Change:{part}.{action}", "reason": "A {phase} example ({code})." } } }
// The phase of a record: a final phase by its status first, then the stage by its exact name, then a stage that starts with the text (case ignored), then the status of the other phases,
// else the default phase. Access: "hidden", "read", "edit" (the permission of the part) and "correct" (also the correction permission and a reason); "default" is every phase not listed.
// Each refusal is one entry of "messages": its code, and its text with {part}, {phase} (titles in the language) and {permission}. A refused change and an allowed one leave a row of the log
// entity, filled by "map" (property: value name); a refusal in a final phase, or for a permission, is a security event, and one in a final phase is also an access denial ("denial").
// Who asks: the steps phase.check and phase.record, the setting "phaseGuard" of operation.invoke and view.move, the "phase" columns of an entity grid, and code through IRecordPhaseAccess.

/// <summary>The names every object of the phase access takes: the one place of them (one list per object).</summary>
internal static class PhaseInputs
{
    // the model: access.phaseAccess and the objects in it
    public static readonly CatalogInputs PhaseAccess = CatalogInputs.Of("model.phaseAccess");
    public static readonly CatalogInputs Stage = CatalogInputs.Of("model.phaseAccess.stage");
    public static readonly CatalogInputs Phases = CatalogInputs.Of("model.phaseAccess.phase");
    public static readonly CatalogInputs Parts = CatalogInputs.Of("model.phaseAccess.part");
    public static readonly CatalogInputs Correct = CatalogInputs.Of("model.phaseAccess.correct");
    public static readonly CatalogInputs Flags = CatalogInputs.Of("model.phaseAccess.flag");
    public static readonly CatalogInputs Messages = CatalogInputs.Of("model.phaseAccess.messages");
    public static readonly CatalogInputs Message = CatalogInputs.Of("model.phaseAccess.message");
    public static readonly CatalogInputs Log = CatalogInputs.Of("model.phaseAccess.log");
    public static readonly CatalogInputs Denial = CatalogInputs.Of("model.phaseAccess.denial");

    // the setting "phaseGuard" of operation.invoke and view.move
    public static readonly CatalogInputs Guard = CatalogInputs.Of("operation.phaseGuard");

    // the parameters of the steps phase.check and phase.record
    public static readonly CatalogInputs Check = CatalogInputs.Of("action:phase.check");
    public static readonly CatalogInputs Record = CatalogInputs.Of("action:phase.record");

    // the "phase" setting of an entity grid
    public static readonly CatalogInputs Columns = CatalogInputs.Of("entity.phase");
}

/// <summary>What a phase lets a user do with a part of a record.</summary>
public enum PhaseLevel { Hidden, Read, Edit, Correct }

/// <summary>A text of the definition in its two languages.</summary>
public sealed record PhaseText(string En, string Fa)
{
    internal static PhaseText Parse(JsonNode? node) => new(KindChecks.Str((node as JsonObject)?["en"]) ?? "", KindChecks.Str((node as JsonObject)?["fa"]) ?? "");
    public string In(bool persian) => persian ? Fa : En;
}

public sealed record RecordPhase(string Key, PhaseText Title, string? Status, string? Stage, string? StageStartsWith, bool Final, bool Default);

public sealed record PhasePart(string Key, PhaseText Title, string Permission, IReadOnlyDictionary<string, PhaseLevel> Access, PhaseLevel Default)
{
    public PhaseLevel In(string phase) => Access.TryGetValue(phase, out var level) ? level : Default;
}

public sealed record PhaseFlag(IReadOnlySet<string> Phases, string Permission);
public sealed record PhaseMessage(string Code, PhaseText Text);
public sealed record PhaseLog(Type Entity, IReadOnlyDictionary<string, string> Map);
public sealed record PhaseDenial(string Resource, string Action, string Reason);

/// <summary>Who asks, from the session of the server (never from a posted value).</summary>
public sealed record PhaseCaller(int? UserId, string? UserName, int? EmployeeId, IReadOnlyList<string> Roles, string? IpAddress = null);

/// <summary>The answer for one change. <see cref="HttpStatus"/>: 403 a permission, 404 no such record, 400 the phase or a reason. <see cref="Phase"/> is null when the record has none.</summary>
public sealed record PhaseDecision(bool Allowed, string Code, PhaseText Message, string? Phase, int HttpStatus)
{
    public TranslatableText Text => TranslatableText.Of(("en", Message.En), ("fa", Message.Fa));

    /// <summary>SCRUM-1350: the stage of the running workflow of the record; null when it has none or it has ended (phase.check returns it, so a rule can ask for a running workflow).</summary>
    public string? Stage { get; init; }
}

/// <summary>What a page may show of one record for one user: its phase, the access and the controls of each part, and the named flags.</summary>
public sealed record PhasePage(RecordPhase Phase, string? Status, string? Stage, IReadOnlyDictionary<string, PhaseLevel> Access, IReadOnlyDictionary<string, bool> Controls,
    IReadOnlyDictionary<string, bool> Flags, bool CanCorrect)
{
    public bool Shows(string part) => Controls.TryGetValue(part, out var shows) && shows;
    public PhaseLevel LevelOf(string part) => Access.TryGetValue(part, out var level) ? level : PhaseLevel.Hidden;
    public bool Flag(string name) => Flags.TryGetValue(name, out var on) && on;
}

/// <summary>The <c>phaseAccess</c> of a model: parsed, checked and decided here (pure; the reads and the log are in <see cref="RecordPhaseAccessService"/>).</summary>
public sealed partial record RecordPhaseAccess(string Status, string? InstanceKey, IReadOnlyList<RecordPhase> Phases, IReadOnlyDictionary<string, PhasePart> Parts, string? CorrectPermission,
    IReadOnlyDictionary<string, PhaseFlag> Flags, IReadOnlyDictionary<string, PhaseMessage> Messages, PhaseLog? Log, PhaseDenial? Denial)
{
    public const string Property = "phaseAccess";
    public const string Allowed = "Allowed";
    public const string Denied = "Denied";

    /// <summary>What a change does to a part (the word of the log).</summary>
    public static readonly IReadOnlyList<string> Actions = ["Add", "Edit", "Remove"];

    /// <summary>The refusals a definition words: the part is hidden, read only in a final phase, read only, its permission, the correction permission, the reason, no such record, no record named.</summary>
    public static IReadOnlyCollection<string> Cases => PhaseInputs.Messages;

    public static readonly PhaseText NotSetUp = new("The phase access of this record is not set up; the change is not allowed.", "دسترسی مرحله‌ای این رکورد تنظیم نشده است؛ تغییر مجاز نیست.");

    // the values a log property may take, with their type
    private static readonly IReadOnlyDictionary<string, Type> LogValues = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        ["recordId"] = typeof(int), ["part"] = typeof(string), ["action"] = typeof(string), ["recordRef"] = typeof(string), ["outcome"] = typeof(string), ["code"] = typeof(string),
        ["status"] = typeof(string), ["stage"] = typeof(string), ["employeeId"] = typeof(int), ["userId"] = typeof(int), ["userName"] = typeof(string), ["now"] = typeof(DateTime),
        ["reason"] = typeof(string), ["before"] = typeof(string), ["after"] = typeof(string), ["security"] = typeof(bool), ["ip"] = typeof(string),
    };
    private static readonly string[] LogRequired = ["recordId", "part", "action", "outcome", "code"];

    // the tables the context itself declares (not the identity ones it inherits), by the name of their entity: the ones a log may be
    private static readonly Lazy<IReadOnlyDictionary<string, Type>> Tables = new(() => typeof(PEMSDbContext).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>)).Select(p => p.PropertyType.GetGenericArguments()[0])
        .GroupBy(t => t.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal));

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Token();

    public static bool IsName(string? name) => name is { Length: > 0 and <= 50 } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>The access level a word names; null for any other text.</summary>
    public static PhaseLevel? Level(string? word) => word switch { "hidden" => PhaseLevel.Hidden, "read" => PhaseLevel.Read, "edit" => PhaseLevel.Edit, "correct" => PhaseLevel.Correct, _ => null };

    /// <summary>The word of an access level, as the definition writes it.</summary>
    public static string Word(PhaseLevel level) => level switch { PhaseLevel.Hidden => "hidden", PhaseLevel.Read => "read", PhaseLevel.Edit => "edit", _ => "correct" };

    private static bool True(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    /// <summary>The phase access of a valid definition; null when the model has none or it cannot be used (a draft that does not validate is never published).</summary>
    public static RecordPhaseAccess? Parse(JsonNode? node)
    {
        if (node is not JsonObject o || KindChecks.Str(o["status"]) is not { } status) return null;
        var phases = (o["phases"] as JsonArray ?? []).OfType<JsonObject>().Where(p => IsName(KindChecks.Str(p["key"])))
            .Select(p => new RecordPhase(KindChecks.Str(p["key"])!, PhaseText.Parse(p["title"]), KindChecks.Str(p["status"]), KindChecks.Str(p["stage"]), KindChecks.Str(p["stageStartsWith"]), True(p["final"]), True(p["default"])))
            .ToList();
        if (phases.Count(p => p.Default) != 1) return null;
        var parts = new Dictionary<string, PhasePart>(StringComparer.Ordinal);
        foreach (var (key, value) in o["parts"] as JsonObject ?? [])
            if (value is JsonObject p && KindChecks.Str(p["permission"]) is { } permission && Level(KindChecks.Str(p["default"])) is { } other)
                parts[key] = new PhasePart(key, PhaseText.Parse(p["title"]), permission, (p["access"] as JsonObject ?? []).Where(a => Level(KindChecks.Str(a.Value)) is not null)
                    .ToDictionary(a => a.Key, a => Level(KindChecks.Str(a.Value))!.Value, StringComparer.Ordinal), other);
        var flags = new Dictionary<string, PhaseFlag>(StringComparer.Ordinal);
        foreach (var (name, value) in o["flags"] as JsonObject ?? [])
            if (value is JsonObject f && KindChecks.Str(f["permission"]) is { } permission) flags[name] = new PhaseFlag(EntityJson.Names(f["phases"]).ToHashSet(StringComparer.Ordinal), permission);
        var messages = (o["messages"] as JsonObject ?? []).Where(m => m.Value is JsonObject && KindChecks.Str(m.Value["code"]) is not null)
            .ToDictionary(m => m.Key, m => new PhaseMessage(KindChecks.Str(m.Value!["code"])!, PhaseText.Parse(m.Value["text"])), StringComparer.Ordinal);
        if (Cases.Any(c => !messages.ContainsKey(c))) return null;
        var log = o["log"] is JsonObject l && Tables.Value.TryGetValue(KindChecks.Str(l["entity"]) ?? "", out var entity)
            ? new PhaseLog(entity, (l["map"] as JsonObject ?? []).Where(m => entity.GetProperty(m.Key) is not null && LogValues.ContainsKey(KindChecks.Str(m.Value) ?? ""))
                .ToDictionary(m => m.Key, m => KindChecks.Str(m.Value)!, StringComparer.Ordinal)) : null;
        var denial = o["denial"] is JsonObject d && KindChecks.Str(d["resource"]) is { } resource && KindChecks.Str(d["action"]) is { } action && KindChecks.Str(d["reason"]) is { } reason
            ? new PhaseDenial(resource, action, reason) : null;
        return new RecordPhaseAccess(status, KindChecks.Str((o["stage"] as JsonObject)?["instanceKey"]), phases, parts, KindChecks.Str((o["correct"] as JsonObject)?["permission"]), flags, messages, log, denial);
    }

    /// <summary>The phase of a record with this status and this workflow stage (null when it has no running one).</summary>
    public RecordPhase Resolve(string? status, string? stage)
        => Phases.FirstOrDefault(p => p.Final && p.Status is not null && p.Status == status)
           ?? Phases.FirstOrDefault(p => p.Stage is not null && p.Stage == stage)
           ?? (string.IsNullOrEmpty(stage) ? null : Phases.FirstOrDefault(p => p.StageStartsWith is not null && stage.StartsWith(p.StageStartsWith, StringComparison.OrdinalIgnoreCase)))
           ?? Phases.FirstOrDefault(p => !p.Final && p.Status is not null && p.Status == status)
           ?? Phases.First(p => p.Default);

    /// <summary>One change of a part in a phase: allowed, or the first refusal that applies.</summary>
    public PhaseDecision Decide(PhasePart part, RecordPhase phase, bool hasPermission, bool hasCorrection, string? reason)
        => part.In(phase.Key) switch
        {
            PhaseLevel.Hidden => Refuse("hidden", part, phase),
            PhaseLevel.Read => Refuse(phase.Final ? "final" : "read", part, phase),
            _ when !hasPermission => Refuse("permission", part, phase, part.Permission),
            PhaseLevel.Edit => Yes(phase),
            _ when !hasCorrection => Refuse("correctPermission", part, phase, CorrectPermission),
            _ when string.IsNullOrWhiteSpace(reason) => Refuse("reason", part, phase),
            _ => Yes(phase),
        };

    private static PhaseDecision Yes(RecordPhase phase) => new(true, Allowed, new PhaseText("", ""), phase.Key, 200);

    /// <summary>Whether the page shows the controls of a part: what <see cref="Decide"/> allows with a reason given.</summary>
    public bool ShowsControls(PhasePart part, RecordPhase phase, bool hasPermission, bool hasCorrection)
        => part.In(phase.Key) switch { PhaseLevel.Edit => hasPermission, PhaseLevel.Correct => hasPermission && hasCorrection, _ => false };

    /// <summary>The refusal of one case, worded by the definition.</summary>
    public PhaseDecision Refuse(string name, PhasePart? part = null, RecordPhase? phase = null, string? permission = null)
    {
        var message = Messages[name];
        string Text(bool persian) => Fill(message.Text.In(persian), token => token switch { "part" => part?.Title.In(persian), "phase" => phase?.Title.In(persian), "permission" => permission, _ => null });
        return new PhaseDecision(false, message.Code, new PhaseText(Text(false), Text(true)), phase?.Key, name is "permission" or "correctPermission" ? 403 : name is "missing" or "noRecord" ? 404 : 400);
    }

    /// <summary>A template with its {tokens} filled once (a filled value is not read again).</summary>
    public static string Fill(string template, Func<string, string?> value) => Token().Replace(template, m => value(m.Groups[1].Value) ?? "");

    // ---- the check of a definition (the names it takes are in PhaseInputs)

    /// <summary>The definition check of a model's <c>phaseAccess</c> against its fields.</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        const string at = "/" + Property;
        const string levels = "An access is hidden, read, edit or correct.";
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "phaseAccess is an object: status, stage, phases, parts, correct, flags, messages, log, denial.")); return; }
        KindChecks.UnknownProperties(o, at, PhaseInputs.PhaseAccess, errors);
        void Texts(JsonNode? text, string where) { if (!KindChecks.IsText(text)) errors.Add(new(where, "missing-translation", "Def_Err_Translation", "A text needs both fa and en.")); }
        void Permission(JsonNode? permission, string where)
        { if (KindChecks.Str(permission) is not { } name || !RecordSql.Permission.IsMatch(name)) errors.Add(new(where, "required", "Def_Err_Required", "A permission is named Resource.Action.")); }
        void Tokens(string? text, string where, params string[] known)
        {
            foreach (Match m in Token().Matches(text ?? ""))
                if (!known.Contains(m.Groups[1].Value, StringComparer.Ordinal)) errors.Add(new(where, "unknown-placeholder", "Def_Err_UnknownField", $"{m.Value} is not a value here ({string.Join(", ", known)})."));
        }
        void Flag(JsonNode? flag, string where) { if (flag is not null && !(flag is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new(where, "wrong-type", "Def_Err_Type", "It is true or false.")); }

        if (KindChecks.Str(o["status"]) is not { } status || RecordFields.Of(type, status) is not { } statusField || statusField.Type is not ("text" or "choice" or "status"))
            errors.Add(new(at + "/status", "unknown-field", "Def_Err_UnknownField", "status is the text, choice or status field of the model that holds the status of a record."));

        string? instanceKey = null;
        if (o["stage"] is JsonObject stage)
        {
            KindChecks.UnknownProperties(stage, at + "/stage", PhaseInputs.Stage, errors);
            instanceKey = KindChecks.Str(stage["instanceKey"]);
            if (instanceKey is null || !instanceKey.Contains("{id}", StringComparison.Ordinal))
                errors.Add(new(at + "/stage/instanceKey", "required", "Def_Err_Required", "instanceKey is the key of the workflow instance of a record, with {id} where its id goes."));
            Tokens(instanceKey, at + "/stage/instanceKey", "id");
        }
        else if (o["stage"] is not null) errors.Add(new(at + "/stage", "wrong-type", "Def_Err_Type", "stage is { instanceKey }."));

        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (o["phases"] is not JsonArray { Count: > 0 } phases) errors.Add(new(at + "/phases", "required", "Def_Err_Required", "phases is the list of the phases of a record."));
        else
        {
            var taken = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < phases.Count; i++)
            {
                var here = $"{at}/phases/{i}";
                if (phases[i] is not JsonObject p) { errors.Add(new(here, "wrong-type", "Def_Err_Type", "A phase is an object.")); continue; }
                KindChecks.UnknownProperties(p, here, PhaseInputs.Phases, errors);
                if (KindChecks.Str(p["key"]) is not { } key || !IsName(key)) errors.Add(new(here + "/key", "invalid-name", "Def_Err_Key", "A phase has a key: letters, digits, - and _, starting with a letter."));
                else if (!keys.Add(key)) errors.Add(new(here + "/key", "duplicate", "Def_Err_Type", $"The phase '{key}' is listed twice."));
                Texts(p["title"], here + "/title");
                Flag(p["final"], here + "/final");
                Flag(p["default"], here + "/default");
                var rules = 0;
                foreach (var name in new[] { "status", "stage", "stageStartsWith" })
                {
                    if (p[name] is null) continue;
                    rules++;
                    if (KindChecks.Str(p[name]) is not { Length: > 0 } text) errors.Add(new($"{here}/{name}", "wrong-type", "Def_Err_Type", $"{name} is a text."));
                    else if (!taken.Add(name + "|" + text)) errors.Add(new($"{here}/{name}", "duplicate", "Def_Err_Type", $"Another phase already answers to {name} '{text}'."));
                    if (name != "status" && o["stage"] is null) errors.Add(new($"{here}/{name}", "required", "Def_Err_Required", "A phase named by a stage needs stage.instanceKey."));
                }
                if (True(p["final"]) && p["status"] is null) errors.Add(new(here + "/status", "required", "Def_Err_Required", "A final phase is known by its status."));
                if (rules == 0 && !True(p["default"])) errors.Add(new(here, "unreachable", "Def_Err_Required", "No record gets into this phase: name its status or its stage, or make it the default."));
            }
            if (phases.OfType<JsonObject>().Count(p => True(p["default"])) != 1) errors.Add(new(at + "/phases", "required", "Def_Err_Required", "Exactly one phase is the default: the phase of a record no other phase fits."));
        }

        var corrects = false;
        if (o["parts"] is not JsonObject { Count: > 0 } parts) errors.Add(new(at + "/parts", "required", "Def_Err_Required", "parts names the parts of a record."));
        else
            foreach (var (key, value) in parts)
            {
                var here = $"{at}/parts/{key}";
                if (!IsName(key)) errors.Add(new(here, "invalid-name", "Def_Err_Key", "A part has a key: letters, digits, - and _, starting with a letter."));
                if (value is not JsonObject p) { errors.Add(new(here, "wrong-type", "Def_Err_Type", "A part is { title, permission, access, default }.")); continue; }
                KindChecks.UnknownProperties(p, here, PhaseInputs.Parts, errors);
                Texts(p["title"], here + "/title");
                Permission(p["permission"], here + "/permission");
                if (Level(KindChecks.Str(p["default"])) is not { } other) errors.Add(new(here + "/default", "required", "Def_Err_Required", "default is the access in every phase not listed. " + levels));
                else corrects |= other == PhaseLevel.Correct;
                if (p["access"] is null) continue;
                if (p["access"] is not JsonObject access) { errors.Add(new(here + "/access", "wrong-type", "Def_Err_Type", "access is { phase: access }. " + levels)); continue; }
                foreach (var (phase, level) in access)
                {
                    if (!keys.Contains(phase)) errors.Add(new($"{here}/access/{phase}", "unknown-phase", "Def_Err_UnknownField", $"'{phase}' is not a phase of the model."));
                    if (Level(KindChecks.Str(level)) is not { } known) errors.Add(new($"{here}/access/{phase}", "wrong-type", "Def_Err_Type", levels));
                    else corrects |= known == PhaseLevel.Correct;
                }
            }

        if (o["correct"] is JsonObject correct)
        {
            KindChecks.UnknownProperties(correct, at + "/correct", PhaseInputs.Correct, errors);
            Permission(correct["permission"], at + "/correct/permission");
        }
        else if (o["correct"] is not null || corrects) errors.Add(new(at + "/correct", "required", "Def_Err_Required", "A part that is corrected in a phase needs correct: { permission }."));

        if (o["flags"] is JsonObject flags)
            foreach (var (name, value) in flags)
            {
                var here = $"{at}/flags/{name}";
                if (!IsName(name)) errors.Add(new(here, "invalid-name", "Def_Err_Key", "A flag has a name: letters, digits, - and _, starting with a letter."));
                if (value is not JsonObject f) { errors.Add(new(here, "wrong-type", "Def_Err_Type", "A flag is { phases, permission }.")); continue; }
                KindChecks.UnknownProperties(f, here, PhaseInputs.Flags, errors);
                Permission(f["permission"], here + "/permission");
                var named = EntityJson.Names(f["phases"]);
                if (named.Count == 0) errors.Add(new(here + "/phases", "required", "Def_Err_Required", "A flag names the phases it is on in."));
                foreach (var phase in named) if (!keys.Contains(phase)) errors.Add(new(here + "/phases", "unknown-phase", "Def_Err_UnknownField", $"'{phase}' is not a phase of the model."));
            }
        else if (o["flags"] is not null) errors.Add(new(at + "/flags", "wrong-type", "Def_Err_Type", "flags is { name: { phases, permission } }."));

        var messages = o["messages"] as JsonObject ?? [];
        KindChecks.UnknownProperties(messages, at + "/messages", PhaseInputs.Messages, errors);
        foreach (var name in Cases)
        {
            var here = $"{at}/messages/{name}";
            if (messages[name] is not JsonObject message) { errors.Add(new(here, "required", "Def_Err_Required", "Each refusal has a message: { code, text }.")); continue; }
            KindChecks.UnknownProperties(message, here, PhaseInputs.Message, errors);
            if (!IsName(KindChecks.Str(message["code"]))) errors.Add(new(here + "/code", "invalid-name", "Def_Err_Key", "A code is one word: letters, digits, - and _."));
            Texts(message["text"], here + "/text");
            foreach (var language in new[] { "en", "fa" }) Tokens(KindChecks.Str((message["text"] as JsonObject)?[language]), here + "/text", "part", "phase", "permission");
        }

        if (o["log"] is JsonObject log)
        {
            KindChecks.UnknownProperties(log, at + "/log", PhaseInputs.Log, errors);
            if (!Tables.Value.TryGetValue(KindChecks.Str(log["entity"]) ?? "", out var entity)) errors.Add(new(at + "/log/entity", "unknown-entity", "Def_Err_UnknownEntity", "entity is the entity of the change log."));
            var map = log["map"] as JsonObject ?? [];
            foreach (var (property, source) in map)
            {
                if (!LogValues.TryGetValue(KindChecks.Str(source) ?? "", out var given)) { errors.Add(new($"{at}/log/map/{property}", "wrong-source", "Def_Err_Type", $"A log value is one of: {string.Join(", ", LogValues.Keys)}.")); continue; }
                if (entity is null) continue;
                var target = entity.GetProperty(property);
                if (target is not { CanWrite: true } || (Nullable.GetUnderlyingType(target.PropertyType) ?? target.PropertyType) != given)
                    errors.Add(new($"{at}/log/map/{property}", "unknown-property", "Def_Err_UnknownProperty", $"'{property}' is not a {given.Name} property of {entity.Name}."));
            }
            var sources = map.Select(m => KindChecks.Str(m.Value)).ToHashSet();
            foreach (var needed in LogRequired) if (!sources.Contains(needed)) errors.Add(new(at + "/log/map", "required", "Def_Err_Required", $"The log keeps '{needed}'."));
        }
        else if (o["log"] is not null) errors.Add(new(at + "/log", "wrong-type", "Def_Err_Type", "log is { entity, map }."));

        if (o["denial"] is JsonObject denial)
        {
            KindChecks.UnknownProperties(denial, at + "/denial", PhaseInputs.Denial, errors);
            foreach (var name in new[] { "resource", "action", "reason" })
            {
                if (KindChecks.Str(denial[name]) is not { Length: > 0 } text) { errors.Add(new($"{at}/denial/{name}", "required", "Def_Err_Required", "denial is { resource, action, reason }.")); continue; }
                if (name == "resource") Tokens(text, $"{at}/denial/{name}"); else Tokens(text, $"{at}/denial/{name}", "part", "action", "phase", "code");
            }
        }
        else if (o["denial"] is not null) errors.Add(new(at + "/denial", "wrong-type", "Def_Err_Type", "denial is { resource, action, reason }."));
    }
}

/// <summary>SCRUM-1350: where a record stands in the flow of its model: the slug of its open step (null: none is open), the title of that step, whether it started in the flow (not a record carried
/// over without a start) and whether the flow still runs.</summary>
public sealed record RecordPosition(string? Status, string? Stage, bool Started, bool Running);

/// <summary>SCRUM-1350: reads <see cref="RecordPosition"/>; null for a model without a flow.</summary>
public interface IRecordFlowPosition
{
    Task<RecordPosition?> ReadAsync(RecordType type, int id, CancellationToken ct);
}

/// <summary>SCRUM-1350: the position from the open task and the start row of the record in the flow's own tables.</summary>
public sealed class RecordFlowPosition(PEMSDbContext db, IServiceProvider services) : IRecordFlowPosition
{
    public async Task<RecordPosition?> ReadAsync(RecordType type, int id, CancellationToken ct)
    {
        if (await ModelFlows.ForAsync(services, type, ct) is not { } flow) return null;
        var started = await ModelFlowActors.StartedAsync(db, flow, type, id, ct);
        var open = (await ModelFlowActors.OpenTaskAsync(db, type, id, ct))?.Status;
        var status = flow.Status(open);
        return new RecordPosition(status?.Slug, status?.En ?? status?.Fa ?? status?.Slug, started, started && status is { Final: false });
    }
}

/// <summary>The phase access of the records of a model: the one gate of every change to a part of a record, and the flags of its page.</summary>
public interface IRecordPhaseAccess
{
    /// <summary>
    /// Decides one change: reads the phase from the database (the status and the current workflow stage) and asks the permissions. A refusal is written to the log of the model, best effort: a log that
    /// fails never lets a change through. <paramref name="recordId"/> null: no record is named, a refusal.
    /// </summary>
    Task<PhaseDecision> AuthorizeAsync(string recordType, int? recordId, string part, string action, PhaseCaller caller, string? reason = null, string? recordRef = null);

    /// <summary>Writes the log row of a change that is saved: who, when, the phase, the values before and after, the reason. It throws when the row cannot be saved.</summary>
    Task RecordChangeAsync(string recordType, int recordId, string part, string action, PhaseCaller caller, string? recordRef, string? reason, string? before, string? after, string? status = null);

    /// <summary>What the page of a record shows to a user with these roles; null for no such record or a model without phase access.</summary>
    Task<PhasePage?> PageAsync(string recordType, int recordId, IReadOnlyCollection<string> roles);
}

public sealed class RecordPhaseAccessService(PEMSDbContext db, IAccessControlService access, RecordTypeRegistry types, EntityCatalog catalog, IRecordFlowPosition? positions = null) : IRecordPhaseAccess
{
    private sealed class StoredStatus { public string? Value { get; set; } }

    /// <summary>The stored status, the value the phases name (the slug of a mapped status, else the stored text) and the current stage.</summary>
    private sealed record State(string? Stored, string? Status, string? Stage, bool Running = false);

    private async Task<(RecordType Type, RecordPhaseAccess Access)?> ModelAsync(string recordType)
        => await types.GetAsync(recordType, CancellationToken.None) is { PhaseAccess: { } phaseAccess } type ? (type, phaseAccess) : null;

    private async Task<State?> StateAsync(RecordType type, RecordPhaseAccess phaseAccess, int id)
    {
        string? stored, status;
        if (type.Adopt is { } adopt && catalog.Get(adopt.Entity) is { } entity && entity.ClrType.GetProperty(entity.KeyProperty)?.PropertyType == typeof(int)
            && (adopt.Values.GetValueOrDefault(phaseAccess.Status)?.Column ?? adopt.Columns.GetValueOrDefault(phaseAccess.Status)) is { } property)
        {
            var read = typeof(RecordPhaseAccessService).GetMethod(nameof(StatusAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
            if (await (Task<StoredStatus?>)read.Invoke(null, [db, entity.KeyProperty, property, id])! is not { } row) return null;
            stored = row.Value;
            status = adopt.Values.GetValueOrDefault(phaseAccess.Status)?.Values.FirstOrDefault(v => v.Value == stored).Key ?? stored;
        }
        else
        {
            if (await RecordFields.RowAsync(db, type, id, CancellationToken.None) is not { } row) return null;
            stored = status = row.GetValueOrDefault(phaseAccess.Status) as string;
        }
        if (phaseAccess.InstanceKey is not { } template)
        {
            // SCRUM-1350: the status of a model with a flow: several of its statuses may share one stored value, and the open step of the record says which of them it is in; the step is the stage
            if (positions is null || ModelFlow.StatusField(type)?.Name != phaseAccess.Status || await positions.ReadAsync(type, id, CancellationToken.None) is not { } position) return new State(stored, status, null);
            if (position.Status is { } slug && (type.Adopt?.Values.GetValueOrDefault(phaseAccess.Status)?.Values.GetValueOrDefault(slug) ?? slug) == stored) status = slug;
            return new State(stored, status, position.Started ? position.Stage : null, position.Running);
        }
        var key = template.Replace("{id}", id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var stage = await db.WorkflowInstances.AsNoTracking().Where(i => i.EntityKey == key).OrderByDescending(i => i.StartDate).ThenByDescending(i => i.WorkflowInstanceId)
            .Select(i => new { Name = i.CurrentStage != null ? i.CurrentStage.Name : null, i.Status }).FirstOrDefaultAsync();
        return new State(stored, status, stage?.Name, stage?.Status == "Running");
    }

    private static Task<StoredStatus?> StatusAsync<T>(PEMSDbContext db, string key, string property, int id) where T : class
        => db.Set<T>().AsNoTracking().Where(e => EF.Property<int>(e, key) == id).Select(e => new StoredStatus { Value = EF.Property<string?>(e, property) }).FirstOrDefaultAsync();

    private async Task<bool> HasAsync(IEnumerable<string> roles, string? permission)
    {
        var dot = permission?.IndexOf('.') ?? -1;
        if (permission is null || dot < 0) return false;
        return (await access.AuthorizeForRolesAsync(roles, permission[..dot], permission[(dot + 1)..])).Allowed;
    }

    public async Task<PhaseDecision> AuthorizeAsync(string recordType, int? recordId, string part, string action, PhaseCaller caller, string? reason = null, string? recordRef = null)
    {
        if (await ModelAsync(recordType) is not { } model || !model.Access.Parts.TryGetValue(part, out var named))
            return new PhaseDecision(false, "NotSetUp", RecordPhaseAccess.NotSetUp, null, 400);
        var phaseAccess = model.Access;
        if (recordId is not { } id) return phaseAccess.Refuse("noRecord");
        if (await StateAsync(model.Type, phaseAccess, id) is not { } state) return phaseAccess.Refuse("missing");

        var phase = phaseAccess.Resolve(state.Status, state.Stage);
        var decision = phaseAccess.Decide(named, phase, await HasAsync(caller.Roles, named.Permission), await HasAsync(caller.Roles, phaseAccess.CorrectPermission), reason);
        if (!decision.Allowed) await LogDeniedAsync(phaseAccess, id, part, action, caller, state, phase, decision, reason, recordRef);
        return decision with { Stage = state.Running ? state.Stage : null };
    }

    private async Task LogDeniedAsync(RecordPhaseAccess phaseAccess, int id, string part, string action, PhaseCaller caller, State state, RecordPhase phase, PhaseDecision decision, string? reason, string? recordRef)
    {
        try { await WriteAsync(phaseAccess.Log, id, part, action, caller, state, RecordPhaseAccess.Denied, decision.Code, recordRef, reason, null, null, phase.Final || decision.HttpStatus == 403); }
        catch (Exception) { db.ChangeTracker.Clear(); /* the log is best effort: the change stays refused */ }

        if (!phase.Final || phaseAccess.Denial is not { } denial) return;
        string Text(string template) => RecordPhaseAccess.Fill(template, token => token switch { "part" => part, "action" => action, "phase" => phase.Key, "code" => decision.Code, _ => null });
        try
        {
            await access.RecordDenialAsync(caller.UserId, denial.Resource, Text(denial.Action), id.ToString(CultureInfo.InvariantCulture), caller.IpAddress, AccessDecisionReason.DeniedByWorkflowState, Text(denial.Reason));
        }
        catch (Exception) { db.ChangeTracker.Clear(); }
    }

    public async Task RecordChangeAsync(string recordType, int recordId, string part, string action, PhaseCaller caller, string? recordRef, string? reason, string? before, string? after, string? status = null)
    {
        if (await ModelAsync(recordType) is not { } model) return;
        var state = await StateAsync(model.Type, model.Access, recordId);
        if (status is not null && state is not null) state = state with { Stored = status };
        await WriteAsync(model.Access.Log, recordId, part, action, caller, state, RecordPhaseAccess.Allowed, RecordPhaseAccess.Allowed, recordRef, reason, before, after, false);
    }

    /// <summary>One row of the log entity, filled by the map of the definition; a value that is null leaves the property as the entity starts it, and the reason is cut to its column.</summary>
    private async Task WriteAsync(PhaseLog? log, int id, string part, string action, PhaseCaller caller, State? state, string outcome, string code, string? recordRef, string? reason, string? before, string? after, bool security)
    {
        if (log is null) return;
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["recordId"] = id, ["part"] = part, ["action"] = action, ["recordRef"] = recordRef, ["outcome"] = outcome, ["code"] = code, ["status"] = state?.Stored, ["stage"] = state?.Stage,
            ["employeeId"] = caller.EmployeeId, ["userId"] = caller.UserId, ["userName"] = caller.UserName, ["now"] = DateTime.Now, ["reason"] = reason, ["before"] = before, ["after"] = after,
            ["security"] = security, ["ip"] = caller.IpAddress,
        };
        var row = Activator.CreateInstance(log.Entity)!;
        foreach (var (property, source) in log.Map)
        {
            if (values[source] is not { } value) continue;
            if (source == "reason" && value is string text && db.Model.FindEntityType(log.Entity)?.FindProperty(property)?.GetMaxLength() is { } max && text.Length > max) value = text[..max];
            log.Entity.GetProperty(property)!.SetValue(row, value);
        }
        db.Add(row);
        await db.SaveChangesAsync();
    }

    public async Task<PhasePage?> PageAsync(string recordType, int recordId, IReadOnlyCollection<string> roles)
    {
        if (await ModelAsync(recordType) is not { } model || await StateAsync(model.Type, model.Access, recordId) is not { } state) return null;
        var phaseAccess = model.Access;
        var phase = phaseAccess.Resolve(state.Status, state.Stage);
        var held = new Dictionary<string, bool>(StringComparer.Ordinal);
        async Task<bool> Holds(string? permission)
        {
            if (permission is null) return false;
            if (!held.TryGetValue(permission, out var has)) held[permission] = has = await HasAsync(roles, permission);
            return has;
        }
        var correction = await Holds(phaseAccess.CorrectPermission);
        var levels = new Dictionary<string, PhaseLevel>(StringComparer.Ordinal);
        var controls = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var part in phaseAccess.Parts.Values)
        {
            levels[part.Key] = part.In(phase.Key);
            controls[part.Key] = phaseAccess.ShowsControls(part, phase, await Holds(part.Permission), correction);
        }
        var flags = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var (name, flag) in phaseAccess.Flags) flags[name] = flag.Phases.Contains(phase.Key) && await Holds(flag.Permission);
        return new PhasePage(phase, state.Stored, state.Stage, levels, controls, flags, correction);
    }
}

/// <summary>A change that was allowed: what its log row says once it is saved.</summary>
public sealed record PhaseGuardPlan(string RecordType, int RecordId, string Part, string Action, string? Reason, string? RecordRef, string? Audit, bool RecordRefFromResult = false, bool BeforeFromResult = false, string? Status = null);

/// <summary>
/// The phase access as a setting of an action: <c>phaseGuard: { recordType, part, action, recordId, reason, recordRef, audit, recordRefFromResult, beforeFromResult }</c>. Before the change
/// <see cref="IRecordPhaseAccess"/> decides (its refusal is the answer); after a change that worked its log row is written, best effort. <c>audit</c> is the text of the values after it, with
/// {argument} placeholders (a format can follow a colon: {start:O}). recordId, reason and recordRef are sources (field:name, literal:text, context:name). recordRefFromResult: the record the row is
/// about is the one the call made (a number, or the last item of its tuple); beforeFromResult: the third item of the tuple is the text of the values before.
/// </summary>
public static partial class PhaseGuard
{
    public const string Setting = "phaseGuard";

    [GeneratedRegex(@"\{(\w+)(?::(\w+))?\}")]
    private static partial Regex Placeholder();

    /// <summary>The model, the part and the action every use names (the part itself is looked up in the model when it runs).</summary>
    internal static IEnumerable<DefinitionFieldError> CheckNames(JsonObject o, string at)
    {
        if (!RecordSql.IsModelKey(EntityJson.Str(o["recordType"]), out _, out _))
            yield return new(at + "/recordType", "wrong-guard", "Def_Err_Type", "recordType is the address of the model with the phase access (module.model).");
        if (!RecordPhaseAccess.IsName(EntityJson.Str(o["part"])))
            yield return new(at + "/part", "wrong-guard", "Def_Err_Type", "part is a part of the phase access of the model.");
        if (!RecordPhaseAccess.Actions.Contains(EntityJson.Str(o["action"]) ?? "", StringComparer.Ordinal))
            yield return new(at + "/action", "wrong-guard", "Def_Err_Type", $"action must be one of: {string.Join(", ", RecordPhaseAccess.Actions)}.");
        if (o["logAs"] is not null && !RecordPhaseAccess.IsName(EntityJson.Str(o["logAs"])))
            yield return new(at + "/logAs", "wrong-guard", "Def_Err_Type", "logAs is the word the log keeps for the change: a letter, then letters or digits.");
    }

    /// <summary>SCRUM-1385: the word the log keeps for a change: <c>logAs</c>, else the action.</summary>
    internal static string LogWord(JsonObject o) => EntityJson.Str(o["logAs"]) ?? EntityJson.Str(o["action"])!;

    public static IEnumerable<DefinitionFieldError> Validate(JsonNode? node, Func<string, bool> isSource)
    {
        const string at = "/" + Setting;
        if (node is null) yield break;
        if (node is not JsonObject guard)
        {
            yield return new(at, "wrong-guard", "Def_Err_Type", "phaseGuard is an object: { recordType, part, action, recordId, reason, recordRef, audit }.");
            yield break;
        }
        foreach (var key in guard.Select(kv => kv.Key).Where(k => !PhaseInputs.Guard.Contains(k)))
            yield return new($"{at}/{key}", "unknown-parameter", "Def_Err_UnknownField", $"'{key}' is not a phase guard setting ({string.Join(", ", PhaseInputs.Guard)}).");
        foreach (var error in CheckNames(guard, at)) yield return error;
        foreach (var name in new[] { "recordId", "reason", "recordRef" })
            if ((name == "recordId" || guard[name] is not null) && !isSource(EntityJson.Str(guard[name]) ?? ""))
                yield return new($"{at}/{name}", "wrong-source", "Def_Err_Type", "A source is field:name, literal:text or context:employeeId|roles|userName|culture.");
        foreach (var name in new[] { "recordRefFromResult", "beforeFromResult" })
            if (guard[name] is { } flag && !(flag is JsonValue v && v.TryGetValue<bool>(out _))) yield return new($"{at}/{name}", "wrong-type", "Def_Err_Type", $"{name} is true or false.");
    }

    private static bool True(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    /// <summary>Asks the phase access. Returns the refusal, or null with the plan to record after the change.</summary>
    public static async Task<(ActionOutcome? Refusal, PhaseGuardPlan? Plan)> AuthorizeAsync(IServiceProvider services, JsonObject guard, Func<string?, string?> resolve, PhaseCaller caller)
    {
        var (refusal, plan, _) = await DecideAsync(services, guard, resolve, caller);
        return (refusal, plan);
    }

    /// <summary>The same with the decision itself (its phase and stage).</summary>
    public static async Task<(ActionOutcome? Refusal, PhaseGuardPlan? Plan, PhaseDecision? Decision)> DecideAsync(IServiceProvider services, JsonObject guard, Func<string?, string?> resolve, PhaseCaller caller)
    {
        if (services.GetService<IRecordPhaseAccess>() is not { } phaseAccess)
            return (ActionOutcome.Refused(TranslatableText.Of(("en", RecordPhaseAccess.NotSetUp.En), ("fa", RecordPhaseAccess.NotSetUp.Fa))), null, null);
        var recordId = int.TryParse(resolve(EntityJson.Str(guard["recordId"])), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : (int?)null;
        var plan = new PhaseGuardPlan(EntityJson.Str(guard["recordType"])!, id, EntityJson.Str(guard["part"])!, LogWord(guard), resolve(EntityJson.Str(guard["reason"])),
            resolve(EntityJson.Str(guard["recordRef"])), EntityJson.Str(guard["audit"]), True(guard["recordRefFromResult"]), True(guard["beforeFromResult"]));
        var decision = await phaseAccess.AuthorizeAsync(plan.RecordType, recordId, plan.Part, plan.Action, caller, plan.Reason, plan.RecordRef);
        return decision.Allowed ? (null, plan, decision) : (ActionOutcome.Refused(decision.Text), null, decision);
    }

    /// <summary>A text with its {argument} placeholders filled from the arguments (a format can follow a colon); null for no text. Pure.</summary>
    public static string? Fill(string? template, IReadOnlyDictionary<string, object?> arguments)
        => template is null ? null : Placeholder().Replace(template, m =>
        {
            arguments.TryGetValue(m.Groups[1].Value, out var value);
            return value is IFormattable f && m.Groups[2].Success ? f.ToString(m.Groups[2].Value, CultureInfo.InvariantCulture) : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        });

    /// <summary>Writes the log row of the change; never throws (the change is already saved). <paramref name="was"/> is the text of the row as it was, when the caller knows it (a step).</summary>
    public static async Task RecordAsync(IServiceProvider services, PhaseGuardPlan plan, PhaseCaller caller, IReadOnlyDictionary<string, object?> arguments, object? answer = null, string? was = null)
    {
        if (services.GetService<IRecordPhaseAccess>() is not { } phaseAccess) return;
        var after = Fill(plan.Audit, arguments);
        var recordRef = plan.RecordRef;
        if (plan.RecordRefFromResult)       // the id of the row the call made: the last item of a tuple answer, or a number
            recordRef = answer switch { System.Runtime.CompilerServices.ITuple t when t.Length > 2 => Convert.ToString(t[t.Length - 1], CultureInfo.InvariantCulture), int or long => Convert.ToString(answer, CultureInfo.InvariantCulture), _ => recordRef };
        // the text of the row as it was, for a removal: the third item of a tuple answer (Success, Error, Before)
        var before = was ?? (plan.BeforeFromResult && answer is System.Runtime.CompilerServices.ITuple b && b.Length > 2 ? b[2] as string : null);
        try { await phaseAccess.RecordChangeAsync(plan.RecordType, plan.RecordId, plan.Part, plan.Action, caller, recordRef, plan.Reason, before, after, plan.Status); }
        catch (Exception) { /* the log is best effort: the change is already saved */ }
    }
}

// The phase access as two steps of action.steps, for a write that is steps over models or entities:
//   { "handler": "phase.check",  "parameters": { "recordType": "shop.order", "part": "Lines", "action": "Add", "optional": true }, "values": { "recordId": "step:row.order", "recordRef": "field:id" } }
//   ... the steps that write ...
//   { "handler": "phase.record", "parameters": { "recordType": "shop.order", "part": "Lines", "action": "Add", "optional": true, "audit": "Code={code}; Name={name}", "before": "Active=true" },
//     "values": { "recordId": "step:row.order", "recordRef": "step:saved.id" } }
// The step values name the record the decision is for (recordId), the row the log line is about (recordRef) and a reason (reason). "optional": a row that belongs to no record is not guarded: the
// step passes and writes nothing; without it a missing record refuses. check: a refusal is logged and is the answer of the step, in both languages; when it passes it returns "phase" (its key)
// and "stage" (the stage of the running workflow, empty without one) for the rules of the next steps. record: one log row, best effort (a failure
// never undoes the change); audit and before are texts with {value} placeholders of the step's values. SCRUM-1385: "logAs" on both is the word the log keeps in place of the action, and the
// value "status" of record is the status the row names when the change itself moved the record (else the status it has now).
// The row of a refusal is kept: with "transaction": false it is written at once; inside a transaction, where it is rolled back with everything else, the refusal is logged again after the
// rollback, in a scope of its own (ActionAfterRollback). The row of a change is written with the change.
public abstract class PhaseGuardStep(IServiceScopeFactory scopes) : IActionHandler
{
    protected IServiceScopeFactory Scopes => scopes;
    public abstract string Key { get; }
    public IReadOnlyCollection<string>? AllowedRoles => null;
    protected abstract CatalogInputs Properties { get; }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("", "required", "Def_Err_Required", $"{Key} needs parameters: recordType, part and action.")];
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of {Key}."));
        errors.AddRange(PhaseGuard.CheckNames(parameters, ""));
        if (parameters["optional"] is { } optional && !(optional is JsonValue ov && ov.TryGetValue<bool>(out _))) errors.Add(new("/optional", "wrong-type", "Def_Err_Type", "optional is true or false: a row that belongs to no record is not guarded."));
        foreach (var name in new[] { "audit", "before" })
            if (parameters[name] is { } text && EntityJson.Str(text) is not { Length: > 0 and <= 500 }) errors.Add(new("/" + name, "wrong-type", "Def_Err_Type", $"{name} is a text with {{value}} placeholders of the step's values."));
        return errors;
    }

    /// <summary>Whether the step has nothing to do: it is optional and the step was given no record.</summary>
    public static bool Skips(JsonObject? parameters, IReadOnlyDictionary<string, string?> values)
        => parameters?["optional"] is JsonValue v && v.TryGetValue<bool>(out var optional) && optional && string.IsNullOrWhiteSpace(values.GetValueOrDefault("recordId"));

    protected static ActionOutcome Passed() => ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal));

    protected static async Task<PhaseCaller> CallerAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var identity = string.IsNullOrEmpty(invocation.UserName) ? null
            : await db.Users.AsNoTracking().Where(u => u.UserName == invocation.UserName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
        return new PhaseCaller(identity?.Id, invocation.UserName, identity?.EmployeeId, invocation.Roles.ToList(), invocation.IpAddress);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Skips(invocation.Parameters, invocation.Values)) return Passed();
        using var scope = ActionScope.Open(scopes);
        return await RunAsync(scope.ServiceProvider, invocation, ct);
    }

    protected abstract Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct);
}

public sealed class PhaseCheckStep(IServiceScopeFactory scopes) : PhaseGuardStep(scopes), IStepResultKeys
{
    public const string HandlerKey = "phase.check";
    public override string Key => HandlerKey;
    protected override CatalogInputs Properties => PhaseInputs.Check;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["phase", "stage"];

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        var guard = new JsonObject
        {
            ["recordType"] = EntityJson.Str(p["recordType"]), ["part"] = EntityJson.Str(p["part"]), ["action"] = EntityJson.Str(p["action"]), ["logAs"] = EntityJson.Str(p["logAs"]),
            ["recordId"] = "field:recordId", ["recordRef"] = "field:recordRef", ["reason"] = "field:reason",
        };
        string? Value(string? source) => source is null ? null : invocation.Values.GetValueOrDefault(source[6..]);
        var caller = await CallerAsync(services, invocation, ct);
        var (refusal, _, decision) = await PhaseGuard.DecideAsync(services, guard, Value, caller);
        if (refusal is not null && services.GetRequiredService<PEMSDbContext>() is { Database.CurrentTransaction: not null } db)
            ActionAfterRollback.Hold(db, async () =>
            {
                using var own = Scopes.CreateScope();
                await PhaseGuard.AuthorizeAsync(own.ServiceProvider, guard, Value, caller);
            });
        return refusal ?? ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["phase"] = decision?.Phase, ["stage"] = decision?.Stage });
    }
}

public sealed class PhaseRecordStep(IServiceScopeFactory scopes) : PhaseGuardStep(scopes)
{
    public const string HandlerKey = "phase.record";
    public override string Key => HandlerKey;
    protected override CatalogInputs Properties => PhaseInputs.Record;

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        if (!int.TryParse(invocation.Values.GetValueOrDefault("recordId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var recordId)) return Passed();   // nothing to write the row on
        var values = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
        var plan = new PhaseGuardPlan(EntityJson.Str(p["recordType"])!, recordId, EntityJson.Str(p["part"])!, PhaseGuard.LogWord(p),
            invocation.Values.GetValueOrDefault("reason"), invocation.Values.GetValueOrDefault("recordRef"), EntityJson.Str(p["audit"]), Status: invocation.Values.GetValueOrDefault("status"));
        await PhaseGuard.RecordAsync(services, plan, await CallerAsync(services, invocation, ct), values, null, PhaseGuard.Fill(EntityJson.Str(p["before"]), values));
        return Passed();
    }
}

/// <summary>
/// The phase access of the record a grid row belongs to, as columns of an entity grid or (SCRUM-1350) of a grid over a model: <c>"phase": { "recordType": "shop.order", "record": "OrderId", "columns": { "canRemove": "controls:Lines" } }</c>.
/// <c>record</c> is the field of the row that holds the id of the record (or the key of the entity itself). A column is <c>controls:Part</c> (whether the reader may change the part),
/// <c>access:Part</c> (hidden, read, edit, correct), <c>flag:name</c>, <c>phase</c>, <c>phaseTitle</c>, <c>final</c> or <c>canCorrect</c>. A computed column may read them. It is for a grid on one
/// record or a few: each record of a page is asked once.
/// </summary>
public static class PhaseColumns
{
    public const string Property = "phase";

    /// <summary>The names of the columns of a <c>phase</c> setting.</summary>
    public static IReadOnlyList<string> Names(JsonNode? node) => ((node as JsonObject)?["columns"] as JsonObject ?? []).Select(c => c.Key).ToList();

    private static bool IsColumn(string? spec)
        => spec is "phase" or "phaseTitle" or "final" or "canCorrect"
           || spec?.Split(':', 2) is ["controls" or "access" or "flag", var name] && RecordPhaseAccess.IsName(name);

    public static void Validate(JsonNode? node, EntityRegistration entity, IReadOnlyList<string> fields, List<DefinitionFieldError> errors) => Validate(node, entity.KeyProperty, fields, EntityCatalog.Camel, errors);

    /// <summary>SCRUM-1350: the same for a grid over a model: the key of a row is <c>id</c> and a field keeps its slug.</summary>
    public static void Validate(JsonNode? node, IReadOnlyList<string> fields, List<DefinitionFieldError> errors) => Validate(node, "id", fields, f => f, errors);

    private static void Validate(JsonNode? node, string keyField, IReadOnlyList<string> fields, Func<string, string> shown, List<DefinitionFieldError> errors)
    {
        const string at = "/" + Property;
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "phase is { recordType, record, columns }.")); return; }
        KindChecks.UnknownProperties(o, at, PhaseInputs.Columns, errors);
        if (!RecordSql.IsModelKey(EntityJson.Str(o["recordType"]), out _, out _)) errors.Add(new(at + "/recordType", "required", "Def_Err_Required", "recordType is the address of the model with the phase access (module.model)."));
        if (EntityJson.Str(o["record"]) is not { } record || record != keyField && !fields.Contains(record, StringComparer.Ordinal))
            errors.Add(new(at + "/record", "not-exposed", "Def_Err_NotReadable", "record is the field of this data source that holds the id of the record."));
        if (o["columns"] is not JsonObject { Count: > 0 } columns) { errors.Add(new(at + "/columns", "required", "Def_Err_Required", "columns names the columns: { name: controls:Part }.")); return; }
        foreach (var (name, spec) in columns)
        {
            if (!RecordPhaseAccess.IsName(name)) errors.Add(new($"{at}/columns/{name}", "invalid-name", "Def_Err_Key", "A column has a name: letters, digits, - and _, starting with a letter."));
            else if (fields.Append(keyField).Any(f => string.Equals(shown(f), name, StringComparison.OrdinalIgnoreCase)))
                errors.Add(new($"{at}/columns/{name}", "duplicate", "Def_Err_Type", $"'{name}' is the key of a field; a phase column has a name of its own."));
            if (!IsColumn(EntityJson.Str(spec))) errors.Add(new($"{at}/columns/{name}", "wrong-type", "Def_Err_Type", "A phase column is controls:Part, access:Part, flag:name, phase, phaseTitle, final or canCorrect."));
        }
    }

    /// <summary>The value of one column; a page that is not there (no such record) shows no control.</summary>
    internal static object? Value(string? spec, PhasePage? page, bool persian)
    {
        var parts = (spec ?? "").Split(':', 2);
        return parts[0] switch
        {
            "controls" => page?.Shows(parts[^1]) ?? false,
            "access" => RecordPhaseAccess.Word(page?.LevelOf(parts[^1]) ?? PhaseLevel.Hidden),
            "flag" => page?.Flag(parts[^1]) ?? false,
            "phase" => page?.Phase.Key,
            "phaseTitle" => page?.Phase.Title.In(persian),
            "final" => page?.Phase.Final ?? false,
            "canCorrect" => page?.CanCorrect ?? false,
            _ => null,
        };
    }

    public static Task FillAsync(IServiceProvider services, JsonNode? node, EntityRegistration entity, IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string culture)
        => FillAsync(services, node, EntityCatalog.Camel(EntityJson.Str((node as JsonObject)?["record"]) ?? entity.KeyProperty), rows, roles, culture);

    /// <summary>SCRUM-1350: the same with the column <paramref name="key"/> of the rows that holds the id of the record.</summary>
    public static async Task FillAsync(IServiceProvider services, JsonNode? node, string key, IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string culture)
    {
        if (node is not JsonObject o || o["columns"] is not JsonObject columns || rows.Count == 0) return;
        var recordType = EntityJson.Str(o["recordType"]) ?? "";
        var phaseAccess = services.GetService<IRecordPhaseAccess>();
        var pages = new Dictionary<int, PhasePage?>();
        foreach (var row in rows)
        {
            PhasePage? page = null;
            if (phaseAccess is not null && int.TryParse(EntityJson.Show(row.GetValueOrDefault(key)), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && !pages.TryGetValue(id, out page))
                pages[id] = page = await phaseAccess.PageAsync(recordType, id, roles);
            foreach (var (name, spec) in columns) row[name] = Value(EntityJson.Str(spec), page, culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase));
        }
    }
}
