using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Workflow;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>
/// SCRUM-1303 (redesign C1): the conversion parity facts of a group, the <c>facts</c> section of its surface. A record module converts to models as JSON only, so the risk is a lost
/// fact. The facts are written in one canonical form for both kinds and keyed by the legacy key, so an old module and its converted module land on the same pointers:
/// <list type="bullet">
/// <item><c>records</c>: per record type (its key) or model (its <c>legacy.recordType</c>, else its key): the facts of each field by its old name (<c>legacy.columns</c> and
/// <c>legacy.choices</c> read back), the unique rules, rules, row access, reminders, search, the read and write permissions and roles, and where a save goes.</item>
/// <item><c>flows</c>: per platform workflow (its key) or model flow (its <c>legacy.workflow</c>, else its key): the actors and SLA of each status, and each transition from, to, roles,
/// permission and <c>forbidInitiator</c>. A model status is named by its old stage key through <c>legacy.stages</c>; the ends are <c>(completed)</c>, <c>(rejected)</c> and
/// <c>(cancelled)</c>. The start and the returned end are one point, <c>(start)</c>: the old engine ended a returned instance and the initiator started it again.</item>
/// </list>
/// Pure, except <see cref="ExtractAsync"/>, which reads the world.
/// </summary>
internal static class SurfaceFacts
{
    public const string Start = "(start)", Completed = "(completed)", Rejected = "(rejected)", Cancelled = "(cancelled)";

    private static readonly JsonSerializerOptions Described = new(PemsJson.Options) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    // ------------------------------------------------------------------ the section

    /// <summary>The facts of the group: its record types and models, its platform workflows and model flows.</summary>
    public static async Task<JsonObject> ExtractAsync(SurfaceWorld world, Func<string?, bool> mine, CancellationToken ct)
    {
        var registry = world.Services.GetRequiredService<RecordTypeRegistry>();
        var lists = await ListCodesAsync(world, ct);
        var records = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var type in (await registry.AllAsync(ct)).Where(t => mine(t.Key)))
            Put(records, Record(type, null, lists, AfterSave(type, null)));
        foreach (var definition in (await world.Store.ListPublishedAsync(SlugKinds.Model, SurfaceWorld.AppKey, ct)).Where(d => mine(d.Key)))
        {
            if (!RecordSql.IsModelKey(definition.Key, out var m, out var x) || Parse(definition.PayloadJson) is not { } root) continue;
            var type = ModelRecords.Parse(m, x, root);
            var save = await world.Store.GetPublishedAsync("action", definition.Key + ".save", SurfaceWorld.AppKey, ct) is { } s ? Parse(s.PayloadJson) : null;
            Put(records, Record(type, root, lists, AfterSave(type, save)));
        }
        var flows = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var d in (await world.Store.ListPublishedAsync(SlugKinds.Workflow, SurfaceWorld.AppKey, ct)).Where(d => mine(d.Key)))
        {
            if (WorkflowDefinitionApplier.IsModelWorkflow(d.PayloadJson))
            {
                // the key of a model's workflow is the model key m.x (as the surface's workflows section reads it)
                if (Parse(d.PayloadJson) is { } root && ModelFlow.Parse(d.Key, d.PayloadJson) is { } flow) Put(flows, ModelFlowFacts(d.Key, flow, root));
                continue;
            }
            if (ShippedWorkflow.Parse(d.PayloadJson).Workflow is { } shipped) Put(flows, PlatformFlowFacts(d.Key, shipped));
        }
        return new JsonObject { ["records"] = Obj(records), ["flows"] = Obj(flows) };
    }

    /// <summary>One entry by its legacy key; a second entry with the same key (an old record type and its converted model both shipped) gets <c>#2</c>.</summary>
    private static void Put(SortedDictionary<string, JsonNode?> into, (string Key, JsonObject Facts) entry)
    {
        var name = entry.Key;
        for (var n = 2; into.ContainsKey(name); n++) name = entry.Key + "#" + n.ToString(CultureInfo.InvariantCulture);
        into[name] = entry.Facts;
    }

    /// <summary>The codes of every value list the package ships (reference data), by the record type that holds the list: each row's <c>code</c>, else its key.</summary>
    private static async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> ListCodesAsync(SurfaceWorld world, CancellationToken ct)
    {
        var codes = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var d in await world.Store.ListPublishedAsync("reference-data", SurfaceWorld.AppKey, ct))
            foreach (var list in (Parse(d.PayloadJson)?["lists"] as JsonArray ?? []).OfType<JsonObject>())
                if (SurfaceExtractor.Str(list["recordType"]) is { } recordType && !codes.ContainsKey(recordType))
                    codes[recordType] = (list["rows"] as JsonArray ?? []).OfType<JsonObject>()
                        .Select(r => SurfaceExtractor.Str(r["values"]?["code"]) ?? SurfaceExtractor.Str(r["key"])).OfType<string>().ToList();
        return codes;
    }

    // ------------------------------------------------------------------ record facts

    /// <summary>Where a save goes: a record type's save goes to its list page (<see cref="ActionConventions"/>); a model's to its list when its save action leads there, else to the record.</summary>
    public static string? AfterSave(RecordType type, JsonObject? modelSave)
    {
        if (!type.IsModel) return "list";
        if (modelSave is null) return null;
        RecordSql.IsModelKey(type.Key, out var m, out var x);
        return SurfaceExtractor.Str(modelSave["redirect"]) == ModelRecords.Address(m, x) ? "list" : "detail";
    }

    /// <summary>
    /// The record facts of a record type (<paramref name="modelRoot"/> null) or a model (its payload, for <c>legacy</c>), keyed by the legacy key. <paramref name="lists"/> holds the codes of
    /// the value lists by their record type.
    /// </summary>
    public static (string Key, JsonObject Facts) Record(RecordType type, JsonObject? modelRoot, IReadOnlyDictionary<string, IReadOnlyList<string>> lists, string? afterSave)
    {
        var legacy = modelRoot is null ? null : ModelLegacy.Parse(modelRoot["legacy"]);
        // a model field by its old name: legacy.columns read back, and a choice filled from a value list by its old column
        var old = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, slug) in legacy?.Columns ?? new Dictionary<string, string>()) old.TryAdd(slug, name);
        foreach (var c in legacy?.Choices ?? []) old.TryAdd(c.Field, c.Column);
        string Name(string field) => old.GetValueOrDefault(field) ?? field;

        var fields = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var f in type.Fields)
        {
            var codes = Codes(f, lists);
            var fallback = type.Defaults?[f.Name];   // a record type's defaults fill what the create leaves empty before the field default
            var value = fallback ?? f.Default;
            var facts = new JsonObject
            {
                ["unique"] = f.Unique ? true : null,
                ["numbering"] = f.Numbering,
                ["choices"] = codes is null ? null : new JsonArray(codes.Select(c => (JsonNode?)c).ToArray()),
                ["default"] = value is null ? null : codes is not null && SurfaceExtractor.Str(value) is { } text ? Code(text) : value.DeepClone(),
                ["formula"] = f.Compute,
                ["formulaSettings"] = f.ComputeSettings,
                ["rollup"] = Node(f.Rollup),
                ["readRoles"] = f.ReadRoles is null ? null : Strings(f.ReadRoles),
                ["writeRoles"] = f.WriteRoles is null ? null : Strings(f.WriteRoles),
            };
            fields[Name(f.Name)] = facts;
        }
        var unique = (type.UniqueRules ?? []).Select(rule =>
        {
            var copy = (JsonObject)rule.DeepClone();
            if (copy["fields"] is JsonArray names) copy["fields"] = new JsonArray(names.Select(n => (JsonNode?)(SurfaceExtractor.Str(n) is { } s ? Name(s) : null)).ToArray());
            return (JsonNode?)copy;
        }).ToArray();
        var result = new JsonObject
        {
            ["fields"] = Obj(fields),
            ["unique"] = unique.Length == 0 ? null : new JsonArray(unique),
            ["rules"] = Node(type.Rules),
            ["rowAccess"] = Node(type.RowAccess),
            ["rowAccessDefaultAll"] = type.RowAccessDefaultAll ? true : null,
            ["rowGrant"] = Node(type.RowGrant),   // SCRUM-1310: the row gate keyed by a granted right
            ["reminders"] = Node(type.Reminders),
            ["search"] = Node(type.Search),
            // who may read and write: the permissions and table-wide roles the record engine checks (RecordAccess); which roles hold a permission is the roles section's
            ["read"] = new JsonObject { ["permission"] = type.ReadPermission, ["roles"] = type.ReadRoles is null ? null : Strings(type.ReadRoles) },
            ["write"] = new JsonObject
            {
                ["create"] = type.CreatePermission, ["edit"] = type.EditPermission, ["delete"] = type.DeletePermission, ["roles"] = type.WriteRoles is null ? null : Strings(type.WriteRoles),
            },
            ["afterSave"] = afterSave,
        };
        return (legacy?.RecordType ?? type.Key, (JsonObject)SurfaceExtractor.Canonical(result)!);
    }

    /// <summary>The choices of a field as codes: a model's own choices, or the rows of the value list a record type's choice or lookup field names. Null for a field with no list.</summary>
    private static IReadOnlyList<string>? Codes(RecordField field, IReadOnlyDictionary<string, IReadOnlyList<string>> lists)
    {
        if (field.Choices is { Count: > 0 } choices) return choices.Select(c => Code(c.Slug)).Order(StringComparer.Ordinal).ToList();
        var list = field.Type == "choice" ? field.List : field.Type == "lookup" ? field.Target : null;
        return list is not null && lists.TryGetValue(list, out var codes) ? codes.Select(Code).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() : null;
    }

    /// <summary>A value list code as the choice slug the conversion makes of it (ModelSchemaPlanner.FillChoices: trimmed, '_' and ' ' to '-', lower case).</summary>
    public static string Code(string code) => code.Trim().Replace('_', '-').Replace(' ', '-').ToLowerInvariant();

    // ------------------------------------------------------------------ flow facts

    /// <summary>The flow facts of a platform workflow, keyed by its key: stages by their keys, transitions from and to the stage keys or the ends.</summary>
    public static (string Key, JsonObject Facts) PlatformFlowFacts(string key, ShippedWorkflow workflow)
    {
        string To(ShippedTransition t) => t.To ?? t.Action switch { "Reject" => Rejected, "Return" => Start, "Cancel" => Cancelled, _ => Completed };
        var stages = workflow.Stages.ToDictionary(s => s.Key, StringComparer.Ordinal);
        var statuses = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var s in workflow.Stages)
        {
            JsonObject actors;
            if (s.Responsible is not null || !string.IsNullOrWhiteSpace(s.ResponsibilityKey))
            {
                var skip = workflow.Transitions.FirstOrDefault(t => t.From == s.Key && t.Action == "Approve");
                actors = Responsibility(s.Responsible?.Key ?? s.ResponsibilityKey!, false, skip is null ? null : To(skip));
            }
            else
            {
                var stageRoles = new List<string>();
                if (s.ResponsibleRole is { } stageRole) stageRoles.Add(stageRole);
                actors = new JsonObject { ["roles"] = Strings(stageRoles) };
            }
            statuses[s.Key] = new JsonObject { ["actors"] = actors, ["sla"] = Sla(s.TimeoutHours, s.EscalationRole) };
        }
        var transitions = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var t in workflow.Transitions)
        {
            // the old engine lets the stage's role take every transition leaving a role stage; a responsibility stage and the start name no role
            var roles = new List<string>();
            if (t.From is not null && stages.TryGetValue(t.From, out var leaves) && leaves.Responsible is null && string.IsNullOrWhiteSpace(leaves.ResponsibilityKey) && leaves.ResponsibleRole is { } role)
                roles.Add(role);
            Add(transitions, t.From ?? Start, To(t), roles, t.Permission is not null, t.ForbidInitiator);
        }
        return (key, Flow(statuses, transitions));
    }

    /// <summary>
    /// The flow facts of a model flow, keyed by its <c>legacy.workflow</c> (else its key). With <c>legacy</c>, a status is named by its old stage key (<c>legacy.stages</c>) or its end;
    /// the B2 and B3 properties (<c>responsible</c>, <c>slaHours</c>, <c>escalationRole</c>, <c>requirePermission</c>) are read from the payload <paramref name="root"/>.
    /// </summary>
    public static (string Key, JsonObject Facts) ModelFlowFacts(string key, ModelFlow flow, JsonObject root)
    {
        // a legacy block of an EF entity flow (IC1) is not a record workflow's: it names no stages, so the flow keeps its own names
        var legacy = root["legacy"] is JsonObject l && l["entity"] is null && SurfaceExtractor.Str(l["workflow"]) is not null ? l : null;
        var stageOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (stage, slug) in legacy?["stages"] as JsonObject ?? []) if (SurfaceExtractor.Str(slug) is { } s) stageOf.TryAdd(s, stage);
        var initial = flow.Initial?.Slug;
        string Name(string slug)
        {
            if (legacy is null) return slug;
            if (stageOf.TryGetValue(slug, out var stage)) return stage;
            if (slug == SurfaceExtractor.Str(legacy["completed"])) return Completed;
            if (slug == SurfaceExtractor.Str(legacy["rejected"])) return Rejected;
            if (slug == SurfaceExtractor.Str(legacy["cancelled"])) return Cancelled;
            if (slug == SurfaceExtractor.Str(legacy["returned"]) || slug == initial) return Start;
            return slug;
        }
        var rawStatuses = (root["statuses"] as JsonArray ?? []).OfType<JsonObject>().Where(s => SurfaceExtractor.Str(s["slug"]) is not null)
            .GroupBy(s => SurfaceExtractor.Str(s["slug"])!).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var rawTransitions = (root["transitions"] as JsonArray ?? []).OfType<JsonObject>().Where(t => SurfaceExtractor.Str(t["slug"]) is not null)
            .GroupBy(t => SurfaceExtractor.Str(t["slug"])!).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var live = flow.Transitions.Where(t => !t.Retired).ToList();

        var statuses = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var s in flow.Statuses.Where(s => !s.Retired))
        {
            var name = Name(s.Slug);
            if (name.StartsWith('(')) continue;   // the start and the ends have no actors
            var raw = rawStatuses.GetValueOrDefault(s.Slug);
            var leaving = live.Where(t => t.From.Contains(s.Slug, StringComparer.Ordinal)).ToList();
            JsonObject actors;
            if (raw?["responsible"] is JsonObject responsible)
            {
                var owner = new ShippedResponsible
                {
                    Kind = SurfaceExtractor.Str(responsible["kind"]) ?? "",
                    Level = responsible["level"] is JsonValue lv && lv.TryGetValue<int>(out var level) ? level : null,
                    Field = SurfaceExtractor.Str(responsible["field"]),
                };
                var skip = SurfaceExtractor.Str(responsible["skip"]) is { } slug ? leaving.FirstOrDefault(t => t.Slug == slug) : null;
                actors = Responsibility(owner.Key, leaving.Any(t => t.Roles.Count > 0), skip is null ? null : Name(skip.To));
            }
            else actors = new JsonObject { ["roles"] = Strings(leaving.SelectMany(t => t.Roles)) };
            var hours = raw?["slaHours"] is JsonValue hv && hv.TryGetValue<int>(out var h) ? h : (int?)null;
            statuses[name] = new JsonObject { ["actors"] = actors, ["sla"] = Sla(hours, SurfaceExtractor.Str(raw?["escalationRole"])) };
        }
        var transitions = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        // a record is created in the initial status: when that is an old stage, the old start transition is the create
        if (initial is not null && Name(initial) is var first && first != Start) Add(transitions, Start, first, [], false, false);
        foreach (var t in live)
        {
            var raw = rawTransitions.GetValueOrDefault(t.Slug);
            var permission = raw?["requirePermission"] is JsonValue pv && pv.TryGetValue<bool>(out var p) && p;
            foreach (var from in t.From) Add(transitions, Name(from), Name(t.To), t.Roles, permission, t.ForbidInitiator);
        }
        return (SurfaceExtractor.Str(legacy?["workflow"]) ?? key, Flow(statuses, transitions));
    }

    /// <summary>The actors of a responsibility stage or responsible status: candidates only, no role or admin bypass, an employee required, the initiator refused, a skip and a refusal.</summary>
    private static JsonObject Responsibility(string responsible, bool roleBypass, string? onSkipped) => new()
    {
        ["candidatesOnly"] = true, ["responsible"] = responsible, ["roleBypass"] = roleBypass, ["employeeRequired"] = true, ["initiatorRefused"] = true,
        ["onSkipped"] = onSkipped, ["onFailed"] = "refuse",
    };

    /// <summary>The SLA of a stage (<c>timeoutHours</c>) or status (<c>slaHours</c>): the hours and the escalation role; neither engine escalates.</summary>
    private static JsonObject? Sla(int? hours, string? escalationRole)
        => hours is null ? null : new JsonObject { ["hours"] = hours, ["escalationRole"] = escalationRole, ["escalates"] = false };

    private static void Add(SortedDictionary<string, JsonNode?> into, string from, string to, IEnumerable<string> roles, bool permission, bool forbidInitiator)
    {
        var key = from + " > " + to;
        var name = key;
        for (var n = 2; into.ContainsKey(name); n++) name = key + "#" + n.ToString(CultureInfo.InvariantCulture);
        into[name] = new JsonObject
        {
            ["from"] = from, ["to"] = to, ["roles"] = Strings(roles), ["permission"] = permission ? true : null, ["forbidInitiator"] = forbidInitiator ? true : null,
        };
    }

    private static JsonObject Flow(SortedDictionary<string, JsonNode?> statuses, SortedDictionary<string, JsonNode?> transitions)
        => (JsonObject)SurfaceExtractor.Canonical(new JsonObject { ["statuses"] = Obj(statuses), ["transitions"] = Obj(transitions) })!;

    // ------------------------------------------------------------------ JSON helpers

    private static JsonObject? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static JsonArray Strings(IEnumerable<string> values) => new(values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(v => (JsonNode?)v).ToArray());

    private static JsonObject Obj(SortedDictionary<string, JsonNode?> pairs) => new(pairs.Select(p => KeyValuePair.Create(p.Key, p.Value)));

    /// <summary>A parsed engine object as JSON (every public property, nulls left out); null for none.</summary>
    private static JsonNode? Node(object? value)
    {
        if (value is null) return null;
        try { return JsonSerializer.SerializeToNode(value, value.GetType(), Described); }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or JsonException) { return value.ToString(); }
    }
}
