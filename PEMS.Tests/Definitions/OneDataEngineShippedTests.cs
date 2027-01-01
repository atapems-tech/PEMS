using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1398: every shipped source and step on records names a model and fields that exist, and a create asks its required fields and its unique sets.</summary>
public sealed class OneDataEngineShippedTests
{
    private static readonly Lazy<Dictionary<string, RecordModel>> Models = new(() => ShippedDefinitions.All("model")
        .ToDictionary(m => m.Key, m => ShippedModels.Bound(m.Key), StringComparer.Ordinal));

    private static void NoProblems(IEnumerable<string> problems) => Assert.True(!problems.Any(), string.Join("\n", problems));   // all of them, not the first five

    private static JsonObject Parameters(string action) => (JsonObject)ShippedDefinitions.Payload("action", action)["parameters"]!;

    private static bool OnModel(JsonNode? parameters) => JsonText.Str(parameters?["model"])?.Contains('.') == true;

    [Fact]
    public void Every_source_of_records_names_a_shipped_model_and_its_fields()
        => NoProblems(ShippedDefinitions.All("data-source").Where(d => JsonText.Str(d.Payload["provider"]) is "record" or "record-options" or "record-aggregate" && OnModel(d.Payload["parameters"]))
            .SelectMany(d => RecordSchemaApplier.Usage(d.Key, (JsonObject)d.Payload["parameters"]!, Models.Value)));

    /// <summary>A page asks its source for one record by a name; a source that reads a value of the request under another name would find nothing.</summary>
    [Fact]
    public void Every_page_asks_for_its_record_by_the_name_its_source_reads()
    {
        var reads = ShippedDefinitions.All("data-source").ToDictionary(d => "/d/" + d.Key, d => Regex.Matches(d.Payload.ToJsonString(), "param:([\\w-]+)").Select(m => m.Groups[1].Value).ToHashSet());
        var asked = ShippedDefinitions.All("page").SelectMany(p => Records(p.Payload).Select(r => (p.Key, Source: (string)r["source"]!, By: (string?)r["idField"] ?? "id"))).ToList();
        Assert.True(asked.Count > 60, asked.Count.ToString());
        NoProblems(asked.Select(a => (a.Key, Url: a.Source.Split('?'), a.By)).Where(a => reads.TryGetValue(a.Url[0], out var names) && names.Count > 0
                && !names.Overlaps(Regex.Matches(a.Url.ElementAtOrDefault(1) ?? "", "(?:^|&)(?:f\\.)?([\\w-]+)=").Select(m => m.Groups[1].Value).Append(a.By)))
            .Select(a => $"{a.Key}: {a.Url[0]} is asked by {a.By}"));
    }

    private static IEnumerable<JsonObject> Records(JsonNode? node) => node switch
    {
        JsonObject o => (o["bindings"]?["record"] is JsonObject r && r["source"] is not null && (bool?)r["first"] != true ? new[] { r } : []).Concat(o.SelectMany(p => Records(p.Value))),
        JsonArray a => a.SelectMany(Records),
        _ => [],
    };

    [Fact]
    public void Every_step_on_records_names_a_shipped_model_and_its_fields()
    {
        var steps = ShippedDefinitions.All("action").SelectMany(d => (d.Payload["parameters"]?["steps"] as JsonArray ?? []).OfType<JsonObject>().Prepend(d.Payload).Select(step => (d.Key, Step: step)));
        NoProblems(steps.Where(s => JsonText.Str(s.Step["handler"]) is "record.create" or "record.update" or "record.read" or "record.createMany" && OnModel(s.Step["parameters"]))
            .SelectMany(s => RecordSchemaApplier.Usage(s.Key, (JsonObject)s.Step["parameters"]!, Models.Value)));
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };

    /// <summary>A gate no model has lets nobody through, and nothing says so before a user presses the button.</summary>
    [Fact]
    public void Every_gate_that_is_asked_is_a_gate_of_its_model()
    {
        var asked = ShippedDefinitions.All("action").Concat(ShippedDefinitions.All("data-source")).SelectMany(d => Objects(d.Payload)
            .Where(o => JsonText.Str(o["gate"]) is not null && OnModel(o)).Select(o => (d.Key, Model: (string)o["model"]!, Gate: (string)o["gate"]!))).Distinct().ToList();
        Assert.True(asked.Count > 200, asked.Count.ToString());
        NoProblems(asked.Where(a => Models.Value.GetValueOrDefault(a.Model)?.Gates?.Gates.ContainsKey(a.Gate) != true).Select(a => $"{a.Key}: {a.Gate} of {a.Model}"));
    }

    /// <summary>A condition word the engine does not know is refused only when the rows are read.</summary>
    [Fact]
    public void Every_condition_on_rows_is_one_the_engine_knows()
    {
        // the columns of an adopted table and the rights of a model have checks of their own; a setting stands in the text only until the source is read
        var conditions = ShippedDefinitions.Containers("model", "module").SelectMany(c => c.Where(p => p.Key is not ("storage" or "access")).SelectMany(p => Objects(p.Value)))
            .Where(o => o["where"] is JsonObject && o["entity"] is null).Select(o => o["where"]!).Where(w => !w.ToJsonString().Contains("settings[", StringComparison.Ordinal)).ToList();
        Assert.True(conditions.Count > 200, conditions.Count.ToString());
        NoProblems(conditions.Where(w => !RecordFilter.IsWhere(w)).Select(w => w.GetPath() + " " + w.ToJsonString()));
    }

    /// <summary>The required fields and the unique sets of a create, of the model and of the action together.</summary>
    [Theory]
    [InlineData("departments-create", "organization.department", "name", "name|code")]
    [InlineData("disciplines-create", "organization.discipline", "code,name", "code|name|import-aliases")]
    [InlineData("discipline-task-add", "workspace.discipline-task", "discipline,title", "")]
    [InlineData("maintenance-groups-create", "organization.maintenance-group", "code,name,discipline", "name|code")]
    [InlineData("mmd-create-sub-group", "organization.maintenance-group", "discipline,parent-group", "code|name")]
    [InlineData("mmd-create-maintenance-type", "maintenance.type", "code,name", "code")]
    [InlineData("mmd-create-equipment-class", "assets.equipment-class", "code,name", "code")]
    [InlineData("standard-reference-create", "maintenance.standard-reference", "code,organization,standard-number,title", "code|organization,standard-number")]
    [InlineData("maintenance-activity-create", "maintenance.activity", "group", "code")]
    [InlineData("evaluation-profile-create", "maintenance.evaluation-profile", "", "code")]
    [InlineData("evaluation-limit-create", "maintenance.evaluation-limit", "evaluation-profile", "")]
    [InlineData("skills-create", "maintenance.skill", "name", "name")]
    [InlineData("storage-locations-create", "warehouse.storage-location", "code,name,warehouse", "warehouse,code")]
    [InlineData("production-work-center-create", "production.work-center", "code,name,functional-location", "code")]
    [InlineData("production-recipe-create", "production.recipe", "code,name,base-output-quantity", "code,version-number")]
    public void A_create_asks_its_gate_its_required_fields_and_its_unique_sets(string action, string model, string required, string unique)
    {
        var p = Parameters(action);
        Assert.Equal((model, "create"), ((string?)p["model"], (string?)p["gate"]));
        var asked = Models.Value[model].Fields.Where(f => f.Required).Select(f => f.Name).Concat(EntityJson.Names(p["required"]));   // of the model, and what this action adds
        Assert.Empty(required.Split(',', StringSplitOptions.RemoveEmptyEntries).Except(asked));
        var rules = (ShippedDefinitions.Payload("model", model)["unique"] as JsonArray ?? []).Where(r => r!["set"] is not { } set || (string?)set == (string?)p["rules"]).Concat(p["unique"] as JsonArray ?? []).ToList();   // the model's rules, then the action's
        Assert.Equal(unique, string.Join("|", rules.Select(u => string.Join(",", EntityJson.Names(u!["fields"])))));
        Assert.All(rules.Concat(p["deny"] as JsonArray ?? []), rule => Assert.False(string.IsNullOrEmpty((string?)rule!["message"]!["fa"]) || string.IsNullOrEmpty((string?)rule["message"]!["en"])));
    }

    [Fact]
    public void Only_the_outgoing_employee_prepares_a_shift_handover_and_its_items_name_fields_that_exist()
    {
        var steps = Parameters("shift-handover-prepare")["steps"]!.AsArray().OfType<JsonObject>().ToDictionary(s => (string)s["as"]!);
        var denied = steps["upd"]["parameters"]!["deny"]!.AsArray();
        Assert.Equal("Only the outgoing employee may prepare this shift handover.", (string?)denied[0]!["message"]!["en"]);
        Assert.Equal("row['status'] != 'Draft'", (string?)denied[^1]!["when"]);

        var items = (JsonObject)steps["items"]["parameters"]!;
        Assert.Equal("ShiftHandover.Prepare", (string?)items["permission"]);
        var sources = items["sources"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.All(sources.Where(s => !RecordCreateManySources.IsLines(s)), source =>
        {
            Assert.True((bool)source["where"]!["is-active"]!);
            var type = Models.Value[(string)source["model"]!];
            var (own, pointed) = RecordCreateManySources.Names((JsonObject)source["map"]!);
            Assert.All(own, name => Assert.NotNull(RecordFields.Of(type, name)));
            Assert.All(pointed, lookup => Assert.All(lookup.Value, name => Assert.NotNull(RecordFields.Of(Models.Value[type.Field(lookup.Key)!.Target!], name))));
        });
        Assert.All(sources, source => Assert.All((JsonObject)source["map"]!, m => Assert.NotNull(Models.Value["work.shift-handover-item"].Field(m.Key))));
    }

    /// <summary>SCRUM-1475: the button of a row posts its id only; what it decides is the action's own, so the save does not ask for it.</summary>
    [Fact]
    public void A_button_of_an_import_row_brings_its_own_decision()
    {
        var model = ShippedModels.Bound("core.staged-import-row");
        var buttons = ShippedDefinitions.All("action").Select(a => a.Key).Where(k => k.EndsWith("-row-include", StringComparison.Ordinal)
            || k.EndsWith("-row-exclude", StringComparison.Ordinal) || k.EndsWith("-row-replace", StringComparison.Ordinal)).ToList();
        Assert.True(buttons.Count > 20, $"only {buttons.Count} buttons were found");
        foreach (var button in buttons)
        {
            var changes = new Dictionary<string, object?> { ["decision"] = null };
            Assert.Null(RecordWrites.ApplyDefaults(model, ShippedDefinitions.Payload("action", button)["parameters"] as JsonObject, changes, "sara", stored: new Dictionary<string, object?>()));
            Assert.Equal(button.EndsWith("-exclude", StringComparison.Ordinal) ? "Exclude" : "Include", changes["decision"]);
        }
    }
}
