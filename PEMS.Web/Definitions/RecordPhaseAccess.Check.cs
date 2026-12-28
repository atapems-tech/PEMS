using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

public sealed partial record RecordPhaseAccess
{
    // ---- the check of a definition (the names it takes are in PhaseInputs)

    /// <summary>The definition check of a model's <c>phaseAccess</c> against its fields.</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o)
            { errors.WrongType(At, "phaseAccess is an object: status, stage, phases, parts, correct, flags, messages, log, denial."); return; }
        new PhaseCheck(o, errors).Run(type);
    }

    private const string At = "/" + Property;

    /// <summary>One run of the check, part by part; <c>_keys</c> are the phases the other parts may name.</summary>
    private sealed class PhaseCheck(JsonObject o, List<DefinitionFieldError> errors)
    {
        private const string Levels = "An access is hidden, read, edit or correct.";
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);

        public void Run(RecordType type)
        {
            KindChecks.UnknownProperties(o, At, PhaseInputs.PhaseAccess, errors);
            if (Str(o["status"]) is not { } status || RecordFields.Of(type, status) is not { } statusField
                || statusField.Type is not ("text" or "choice" or "status"))
                errors.UnknownField(At + "/status", "status is the text, choice or status field of the model that holds the status of a record.");
            Phases();
            Correction(Parts());
            Flags();
            Messages();
            Log();
            Denial();
        }

        private void Texts(JsonNode? text,
            string where) { if (!KindChecks.IsText(text)) errors.Add(new(where, "missing-translation", "Def_Err_Translation", "A text needs both fa and en."));
            }
        private void Permission(JsonNode? permission, string where)
        { if (Str(permission) is not { } name || !RecordSql.Permission.IsMatch(name)) errors.Required(where, "A permission is named Resource.Action."); }
        private void Tokens(string? text, string where, params string[] known)
        {
            foreach (Match m in Token().Matches(text ?? ""))
                if (!known.Contains(m.Groups[1].Value, StringComparer.Ordinal))
                    errors.Add(new(where, "unknown-placeholder", "Def_Err_UnknownField", $"{m.Value} is not a value here ({string.Join(", ", known)})."));
        }
        private void Flag(JsonNode? flag, string where) { if (flag is not null && !IsYesNo(flag)) errors.WrongType(where, "It is true or false."); }

        /// <summary>The phases of a record: each has a key and a way in, and exactly one is the default.</summary>
        private void Phases()
        {
            if (o["phases"] is not JsonArray { Count: > 0 } phases)
                { errors.Required(At + "/phases", "phases is the list of the phases of a record."); return; }
            var taken = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < phases.Count; i++) Phase(phases[i], $"{At}/phases/{i}", taken);
            if (phases.OfType<JsonObject>().Count(p => On(p["default"])) != 1)
                errors.Required(At + "/phases", "Exactly one phase is the default: the phase of a record no other phase fits.");
        }

        private void Phase(JsonNode? node, string here, HashSet<string> taken)
        {
            if (node is not JsonObject p) { errors.WrongType(here, "A phase is an object."); return; }
            KindChecks.UnknownProperties(p, here, PhaseInputs.Phases, errors);
            if (Str(p["key"]) is not { } key || !IsName(key))
                errors.InvalidName(here + "/key", "A phase has a key: letters, digits, - and _, starting with a letter.");
            else if (!_keys.Add(key)) errors.Add(new(here + "/key", "duplicate", "Def_Err_Type", $"The phase '{key}' is listed twice."));
            Texts(p["title"], here + "/title");
            Flag(p["final"], here + "/final");
            Flag(p["default"], here + "/default");
            var rules = 0;
            foreach (var name in new[] { "status", "stage" })
            {
                if (p[name] is null) continue;
                rules++;
                if (Str(p[name]) is not { Length: > 0 } text) errors.WrongType($"{here}/{name}", $"{name} is a text.");
                else if (!taken.Add(name + "|" + text))
                    errors.Add(new($"{here}/{name}", "duplicate", "Def_Err_Type", $"Another phase already answers to {name} '{text}'."));
            }
            if (On(p["final"]) && p["status"] is null) errors.Required(here + "/status", "A final phase is known by its status.");
            if (rules == 0 && !On(p["default"]))
                errors.Add(new(here, "unreachable", "Def_Err_Required",
                    "No record gets into this phase: name its status or its stage, or make it the default."));
        }

        /// <summary>The parts of a record and their access in each phase; true when one is corrected in a phase.</summary>
        private bool Parts()
        {
            var corrects = false;
            if (o["parts"] is not JsonObject { Count: > 0 } parts) { errors.Required(At + "/parts", "parts names the parts of a record."); return false; }
            foreach (var (key, value) in parts)
            {
                var here = $"{At}/parts/{key}";
                if (!IsName(key)) errors.InvalidName(here, "A part has a key: letters, digits, - and _, starting with a letter.");
                if (value is not JsonObject p) { errors.WrongType(here, "A part is { title, permission, access, default }."); continue; }
                KindChecks.UnknownProperties(p, here, PhaseInputs.Parts, errors);
                Texts(p["title"], here + "/title");
                Permission(p["permission"], here + "/permission");
                if (Level(Str(p["default"])) is not { } other)
                    errors.Required(here + "/default", "default is the access in every phase not listed. " + Levels);
                else corrects |= other == PhaseLevel.Correct;
                if (p["access"] is null) continue;
                if (p["access"] is not JsonObject access) { errors.WrongType(here + "/access", "access is { phase: access }. " + Levels); continue; }
                foreach (var (phase, level) in access)
                {
                    if (!_keys.Contains(phase))
                        errors.Add(new($"{here}/access/{phase}", "unknown-phase", "Def_Err_UnknownField", $"'{phase}' is not a phase of the model."));
                    if (Level(Str(level)) is not { } known) errors.WrongType($"{here}/access/{phase}", Levels);
                    else corrects |= known == PhaseLevel.Correct;
                }
            }
            return corrects;
        }

        private void Correction(bool corrects)
        {
            if (o["correct"] is JsonObject correct)
            {
                KindChecks.UnknownProperties(correct, At + "/correct", PhaseInputs.Correct, errors);
                Permission(correct["permission"], At + "/correct/permission");
            }
            else if (o["correct"] is not null || corrects)
                errors.Required(At + "/correct", "A part that is corrected in a phase needs correct: { permission }.");
        }

        private void Flags()
        {
            if (o["flags"] is JsonObject flags)
                foreach (var (name, value) in flags)
                {
                    var here = $"{At}/flags/{name}";
                    if (!IsName(name)) errors.InvalidName(here, "A flag has a name: letters, digits, - and _, starting with a letter.");
                    if (value is not JsonObject f) { errors.WrongType(here, "A flag is { phases, permission }."); continue; }
                    KindChecks.UnknownProperties(f, here, PhaseInputs.Flags, errors);
                    Permission(f["permission"], here + "/permission");
                    var named = EntityJson.Names(f["phases"]);
                    if (named.Count == 0) errors.Required(here + "/phases", "A flag names the phases it is on in.");
                    foreach (var phase in named)
                        if (!_keys.Contains(phase))
                            errors.Add(new(here + "/phases", "unknown-phase", "Def_Err_UnknownField", $"'{phase}' is not a phase of the model."));
                }
            else if (o["flags"] is not null) errors.WrongType(At + "/flags", "flags is { name: { phases, permission } }.");
        }

        private void Messages()
        {
            var messages = o["messages"] as JsonObject ?? [];
            KindChecks.UnknownProperties(messages, At + "/messages", PhaseInputs.Messages, errors);
            foreach (var name in Cases)
            {
                var here = $"{At}/messages/{name}";
                if (messages[name] is not JsonObject message) { errors.Required(here, "Each refusal has a message: { code, text }."); continue; }
                KindChecks.UnknownProperties(message, here, PhaseInputs.Message, errors);
                if (!IsName(Str(message["code"]))) errors.InvalidName(here + "/code", "A code is one word: letters, digits, - and _.");
                Texts(message["text"], here + "/text");
                foreach (var language in new[] { "en", "fa" })
                    Tokens(Str((message["text"] as JsonObject)?[language]), here + "/text", "part", "phase", "permission");
            }
        }

        private void Log()
        {
            if (o["log"] is JsonObject log)
            {
                KindChecks.UnknownProperties(log, At + "/log", PhaseInputs.Log, errors);
                if (!Tables.Value.TryGetValue(Str(log["entity"]) ?? "", out var entity))
                    errors.Add(new(At + "/log/entity", "unknown-entity", "Def_Err_UnknownEntity", "entity is the entity of the change log."));
                var map = log["map"] as JsonObject ?? [];
                foreach (var (property, source) in map)
                {
                    if (!LogValues.TryGetValue(Str(source) ?? "", out var given))
                        { errors.Add(new($"{At}/log/map/{property}", "wrong-source", "Def_Err_Type",
                            $"A log value is one of: {string.Join(", ", LogValues.Keys)}.")); continue; }
                    if (entity is null) continue;
                    var target = entity.GetProperty(property);
                    if (target is not { CanWrite: true } || target.IsSecret()
                        || (Nullable.GetUnderlyingType(target.PropertyType) ?? target.PropertyType) != given)
                        errors.Unknown($"{At}/log/map/{property}", $"'{property}' is not a {given.Name} property of {entity.Name}.");
                }
                var sources = map.Select(m => Str(m.Value)).ToHashSet();
                foreach (var needed in LogRequired) if (!sources.Contains(needed)) errors.Required(At + "/log/map", $"The log keeps '{needed}'.");
            }
            else if (o["log"] is not null) errors.WrongType(At + "/log", "log is { entity, map }.");
        }

        private void Denial()
        {
            if (o["denial"] is JsonObject denial)
            {
                KindChecks.UnknownProperties(denial, At + "/denial", PhaseInputs.Denial, errors);
                foreach (var name in new[] { "resource", "action", "reason" })
                {
                    if (Str(denial[name]) is not { Length: > 0 } text)
                        { errors.Required($"{At}/denial/{name}", "denial is { resource, action, reason }."); continue; }
                    if (name == "resource") Tokens(text, $"{At}/denial/{name}"); else Tokens(text, $"{At}/denial/{name}", "part", "action", "phase", "code");
                }
            }
            else if (o["denial"] is not null) errors.WrongType(At + "/denial", "denial is { resource, action, reason }.");
        }
    }
}
