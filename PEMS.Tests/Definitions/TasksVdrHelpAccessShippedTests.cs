using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: every write and every row of the Tasks, VDR and Help modules asks a right: a user who holds nothing passes no gate, and a write open to
/// everyone without a gate is listed here by name, so a new one fails until it is decided. No database.
/// </summary>
public sealed class TasksVdrHelpAccessShippedTests
{
    private static readonly string[] Prefixes = ["tm-", "task-", "vdr-", "help-"];
    private static readonly string[] Modules = ["tasks.", "vdr.", "help."];

    /// <summary>Write handlers of a step and the model verbs they need (the verbs a model leaves to everyone need a gate).</summary>
    private static readonly Dictionary<string, string[]> Writes = new(StringComparer.Ordinal)
    {
        ["record.create"] = ["create"], ["record.update"] = ["edit"], ["record.delete"] = ["delete"], ["record.save"] = ["create", "edit"], ["record.toggle"] = ["edit"],
    };

    /// <summary>The writes left open to every signed-in user by design: a file of a submission, whose own row asks the right; the models are row scoped by VDR.View.</summary>
    private static readonly HashSet<string> OpenWrites = new(StringComparer.Ordinal)
    {
        "vdr-submission-file|record.create|vdr.file",
        "vdr-import-row-exclude|record.update|core.staged-import-row", "vdr-import-row-include|record.update|core.staged-import-row",   // the row access of the import row decides, by its batch
        "task-add-meeting-item|record.create|tasks.item",   // a meeting action item: no Task.Create gate (TasksMeetingAccessShippedTests); the model is row scoped by Task.View
    };

    private static IEnumerable<string> ModelKeys() => ShippedDefinitions.All("model").Select(d => d.Key).Where(k => Modules.Any(m => k.StartsWith(m, StringComparison.Ordinal)));

    private static IEnumerable<string> ActionKeys() => ShippedDefinitions.All("action").Select(d => d.Key).Where(k => Prefixes.Any(p => k.StartsWith(p, StringComparison.Ordinal)));

    /// <summary>The model's access properties (gates, conditions, everyone, rowAccess) as the record engine reads them: <see cref="ShippedDefinitions"/> gives the flat old-kind payload, the sectioned container's access section is already flattened into it.</summary>
    private static JsonObject Access(string model) => ShippedDefinitions.Payload("model", model);

    /// <summary>The model as the record engine reads it, bound to a user who holds <paramref name="permissions"/> (and no looked-up model: a gate through a lookup fails closed).</summary>
    private static RecordModel Bound(string key, params string[] permissions)
    {
        var payload = ShippedDefinitions.Payload("model", key);
        var access = Access(key);
        var flat = new JsonObject { ["fields"] = payload["fields"]?.DeepClone(), ["gates"] = access["gates"]?.DeepClone(), ["conditions"] = access["conditions"]?.DeepClone() };
        var parts = key.Split('.', 2);
        return ModelRecords.Parse(parts[0], parts[1], flat) with { RowBound = new RowAccessBound(new HashSet<string>(permissions, StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>()) };
    }

    private static IEnumerable<(string Handler, JsonObject Parameters)> Steps(JsonObject action)
    {
        var parameters = action["parameters"] as JsonObject ?? [];
        if (action["handler"]?.GetValue<string>() != "action.steps") { yield return (action["handler"]?.GetValue<string>() ?? "", parameters); yield break; }
        foreach (var step in (parameters["steps"] as JsonArray ?? []).OfType<JsonObject>())
            yield return (step["handler"]?.GetValue<string>() ?? "", step["parameters"] as JsonObject ?? []);
    }

    // ---------- (1) the gate answer ----------

    private const string Item = """
        { "fields": [ { "slug": "title", "type": "text" }, { "slug": "owner", "type": "number" } ],
          "gates": {
            "edit":   { "permission": "Task.Edit", "where": { "is-active": true } },
            "open":   { "where": { "is-active": true } },
            "either": { "anyOf": ["edit", "manage"] },
            "manage": { "permission": "Task.Manage" },
            "none":   { "anyOf": ["edit", "manage"], "permission": "Task.Nothing" },
            "loop":   { "anyOf": ["loop"] } } }
        """;

    private static RecordModel Synthetic(params string[] permissions)
        => ModelRecords.Parse("wq", "item", Item) with { RowBound = new RowAccessBound(new HashSet<string>(permissions, StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>()) };

    [Fact]
    public void A_gate_whose_permission_is_not_held_is_not_possible_and_a_where_gate_is()
    {
        Assert.False(RecordGates.Possible(Synthetic(), "edit"));
        Assert.True(RecordGates.Possible(Synthetic("Task.Edit"), "edit"));
        Assert.True(RecordGates.Possible(Synthetic(), "open"));            // a row condition cannot be told without a row: possible
        Assert.False(RecordGates.Possible(Synthetic("Task.Edit"), "unknown"));
    }

    [Fact]
    public void An_anyOf_gate_is_possible_when_one_alternative_is_and_not_when_all_are_refused()
    {
        Assert.False(RecordGates.Possible(Synthetic(), "either"));
        Assert.True(RecordGates.Possible(Synthetic("Task.Manage"), "either"));
        Assert.True(RecordGates.Possible(Synthetic("Task.Edit"), "either"));
        Assert.False(RecordGates.Possible(Synthetic("Task.Edit", "Task.Manage"), "none"));   // its own permission is missing as well
        Assert.False(RecordGates.Possible(Synthetic(), "loop"));                              // a gate that names itself never lets anything through
    }

    // ---------- (2) a user with no roles and no permissions ----------

    [Fact]
    public void Every_gate_a_shipped_write_names_exists_and_is_refused_to_a_user_who_holds_nothing()
    {
        var checkedGates = 0;
        foreach (var key in ActionKeys())
            foreach (var (handler, parameters) in Steps(ShippedDefinitions.Payload("action", key)))
            {
                if (parameters["gate"]?.GetValue<string>() is not { } gate || parameters["model"]?.GetValue<string>() is not { } model) continue;
                var gates = Access(model)["gates"] as JsonObject;
                Assert.True(gates?.ContainsKey(gate) == true, $"{key}: {handler} names gate '{gate}', which {model} does not define.");
                Assert.False(RecordGates.Possible(Bound(model), gate), $"{key}: gate '{model}.{gate}' lets a user with no permission through.");
                checkedGates++;
            }
        Assert.True(checkedGates > 10);
    }

    [Fact]
    public void Every_gate_with_a_permission_and_no_alternatives_is_possible_for_its_holder()
    {
        foreach (var model in ModelKeys())
            foreach (var (name, node) in Access(model)["gates"] as JsonObject ?? [])
            {
                if (node is not JsonObject gate || gate["permission"]?.GetValue<string>() is not { } permission || gate["anyOf"] is not null) continue;
                Assert.False(RecordGates.Possible(Bound(model), name), $"{model}.{name} is possible without {permission}.");
                Assert.True(RecordGates.Possible(Bound(model, permission), name), $"{model}.{name} is not possible with {permission}.");
            }
    }

    [Fact]
    public void A_gate_without_a_permission_is_one_of_the_known_ones()
    {
        var open = new List<string>();
        foreach (var model in ModelKeys())
            foreach (var (name, node) in Access(model)["gates"] as JsonObject ?? [])
                if (node is JsonObject gate && gate["permission"] is null && RecordGates.Possible(Bound(model), name)) open.Add(model + "." + name);
        // who scheduled a meeting may change it (decided 2026-12-31)
        Assert.Equal(["tasks.meeting.organizer", "tasks.meeting.change", "tasks.work-space.lead"], open);   // a membership condition of the space, asked per row; the other gate without a permission (tasks.link remove) goes through the gates of its two items
    }

    [Fact]
    public void A_write_open_to_everyone_without_a_gate_is_one_of_the_listed_comment_and_attachment_writes()
    {
        var open = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var key in ActionKeys())
        {
            var action = ShippedDefinitions.Payload("action", key);
            if ((string?)action["permission"] == "VDR.Edit") continue;   // the action asks the right itself
            foreach (var (handler, parameters) in Steps(action))
            {
                if (!Writes.TryGetValue(handler, out var verbs) || parameters["model"]?.GetValue<string>() is not { } model) continue;
                if (parameters["gate"] is not null) continue;
                var everyone = (Access(model)["everyone"] as JsonArray ?? []).Select(v => v?.GetValue<string>()).OfType<string>().ToList();
                if (verbs.Any(everyone.Contains)) open.Add($"{key}|{handler}|{model}");
            }
        }
        Assert.Equal(OpenWrites.OrderBy(x => x, StringComparer.Ordinal), open);
    }

    [Theory]
    [InlineData("vdr-comments", "status", "vdr-comment-action")]
    [InlineData("vdr-comments", "reply", "vdr-comment-reply")]
    [InlineData("vdr-head", "add-comment", "vdr-comment-add")]
    [InlineData("vdr-submissions", "comment-sheet", "vdr-comment-sheet")]
    [InlineData("vdr-submissions", "reply-sheet", "vdr-reply-sheet")]
    public void A_comment_a_reply_and_sheets_ask_the_edit_right_in_the_form_and_on_the_button(string list, string button, string form)
    {
        Assert.Equal("VDR.Edit", (string?)ShippedDefinitions.Payload("action", form)["permission"]);
        var asked = Objects(ShippedDefinitions.Payload("component", list)).Single(o => o["key"]?.ToString() == button && o["url"]?.ToString().StartsWith("/f/" + form + "?", StringComparison.Ordinal) == true);
        Assert.Equal("VDR.Edit", (string?)asked["permission"]);
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };

    [Fact]
    public void Every_model_of_the_three_modules_reads_no_row_without_a_rule_that_asks_a_permission_a_role_or_a_where()
    {
        foreach (var model in ModelKeys())
        {
            if (model == "help.category") continue;   // reference data every reader lists
            if (model is "tasks.meeting" or "tasks.attendee") { Assert.Contains("read", Access(model)["everyone"]!.AsArray().Select(x => x!.GetValue<string>())); continue; }   // meetings need no permission beyond signing in (SCRUM-1100): the old catalog rows had no row scope, so the models read for everyone, as before
            if (model == "vdr.settings") { Assert.Null(Access(model)["everyone"]); continue; }   // one row of limits, read and changed with its own right only, as the settings of every module
            var rowAccess = Access(model)["rowAccess"] as JsonObject;
            Assert.True(rowAccess is not null, $"{model} has no row access.");
            Assert.Equal("none", rowAccess!["default"]?.GetValue<string>());   // a row no rule lets through is not read
            var rules = (rowAccess["rules"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            Assert.NotEmpty(rules);
            foreach (var rule in rules)
                Assert.True(rule["permission"] is not null || rule["roles"] is not null || (rule["everyone"] is not null && rule["where"] is not null), $"{model}: a row rule is open to everyone without a where.");
            Assert.NotNull(RecordRowAccess.Parse(rowAccess));
        }
    }

    [Fact]
    public void The_models_the_open_writes_touch_are_row_scoped_by_the_view_permission()
    {
        foreach (var model in OpenWrites.Select(w => w.Split('|')[2]).Distinct())
        {
            if (model == "core.staged-import-row") { Assert.NotNull(Access(model)["rowAccess"]!["grant"]); continue; }   // whoever may read the batch of its import
            var rules = (Access(model)["rowAccess"]!["rules"] as JsonArray)!.OfType<JsonObject>().ToList();
            var view = model.StartsWith("tasks.", StringComparison.Ordinal) ? "Task.View" : "VDR.View";
            // the engineering document module writes the same hold, comment and file rows: its own view permission is the second row rule of the shared models (pitfall 113)
            Assert.All(rules, r => Assert.Contains(r["permission"]?.GetValue<string>(), new[] { view, "EngineeringDocuments.View" }));
        }
    }
}
