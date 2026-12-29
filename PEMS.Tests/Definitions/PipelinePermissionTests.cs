using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1090: a pipeline hands its <c>permission</c> to the record sources it reads (<see cref="IReadsUnderPermission"/>), so the maintenance and reliability models give their rows to the readers
/// of one permission and every page of another module reads them through its own sources only.
/// </summary>
public sealed class PipelinePermissionTests
{
    private sealed class Store(params (string Key, string Payload)[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.Where(i => i.Key == key).Select(i => new PublishedDefinition("data-source", i.Key, "core", 1, i.Payload, "h")).FirstOrDefault());
    }

    private sealed class Holds(string held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || permission == held);
    }

    /// <summary>Notes the permission it is read under; a provider that does not ask one is never handed any.</summary>
    private class Rows(string key) : IGridDataProvider
    {
        public readonly List<string?> Under = [];
        public string Key => key;
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            Under.Add(request.Parameters.GetValueOrDefault("permission"));
            return Task.FromResult<(IReadOnlyList<object>, int)>((new object[] { new Dictionary<string, object?> { ["id"] = 1 } }, 1));
        }
    }

    private sealed class AskingRows() : Rows("asking"), IReadsUnderPermission;

    private const string Stages = """ "stages": [ { "sort": ["id"] } ] """;

    private static async Task<(DataStatus Status, AskingRows Asking, Rows Plain)> ReadAsync(string key, string held, params (string Key, string Payload)[] sources)
    {
        var (asking, plain) = (new AskingRows(), new Rows("plain"));
        var services = new ServiceCollection();
        services.AddSingleton<IGridDataProvider>(asking).AddSingleton<IGridDataProvider>(plain).AddSingleton<IGridDataProvider>(sp => new RowsPipelineProvider(sp.GetRequiredService<IServiceScopeFactory>()));
        services.AddSingleton<IDefinitionStore>(new Store(sources)).AddSingleton<IDefinitionAccess>(new Holds(held)).AddScoped<ParameterSettings>().AddScoped<DataSourceExecutor>();
        await using var provider = services.BuildServiceProvider();
        // a permission named by the request never reaches the parameters
        var asked = new Dictionary<string, string?> { ["permission"] = "Asked.View" };
        var result = await provider.GetRequiredService<DataSourceExecutor>().QueryAsync(key, asked, "en", ["R"], "sara");
        Assert.Equal(result.Status == DataStatus.Ok, await provider.GetRequiredService<DataSourceExecutor>().AccessAsync(key, "en", ["R"], "sara") == DataStatus.Ok);   // the access check says what the run does
        return (result.Status, asking, plain);
    }

    /// <summary>SCRUM-1427: a shared list of stages brings the rights of the sources it reads, and one that is not there refuses the run instead of leaving its stages out.</summary>
    [Fact]
    public async Task Shared_stages_are_read_and_refused_as_stages_of_the_pipeline_itself()
    {
        (string, string)[] sources =
        [
            ("rows", """{ "kind": "grid", "provider": "asking" }"""), ("secret", """{ "kind": "grid", "provider": "asking", "permission": "Secret.View" }"""), ("open", """{ "kind": "grid", "provider": "asking" }"""),
            ("ending", """{ "kind": "grid", "provider": "rows-pipeline", "parameters": { "source": "rows", "stages": [ { "join": { "source": "open", "match": { "id": "id" }, "columns": { "a": "id" } } } ] } }"""),
            ("closed-ending", """{ "kind": "grid", "provider": "rows-pipeline", "parameters": { "source": "rows", "stages": [ { "join": { "source": "secret", "match": { "id": "id" }, "columns": { "a": "id" } } } ] } }"""),
            ("page", """{ "kind": "grid", "provider": "rows-pipeline", "permission": "Shop.View", "parameters": { "source": "rows", "permission": "Shop.View", "stages": [ { "stages": "ending" } ] } }"""),
            ("closed", """{ "kind": "grid", "provider": "rows-pipeline", "permission": "Shop.View", "parameters": { "source": "rows", "permission": "Shop.View", "stages": [ { "stages": "closed-ending" } ] } }"""),
            ("lost", """{ "kind": "grid", "provider": "rows-pipeline", "permission": "Shop.View", "parameters": { "source": "rows", "permission": "Shop.View", "stages": [ { "stages": "gone" } ] } }"""),
        ];
        var (status, asking, _) = await ReadAsync("page", "Shop.View", sources);
        Assert.Equal(DataStatus.Ok, status);
        Assert.Equal(["Shop.View", "Shop.View"], asking.Under);
        Assert.Equal(DataStatus.Forbidden, (await ReadAsync("closed", "Shop.View", sources)).Status);
        Assert.NotEqual(DataStatus.Ok, (await ReadAsync("lost", "Shop.View", sources)).Status);
    }

    [Fact]
    public async Task A_pipeline_hands_its_permission_to_the_sources_it_reads_also_through_another_pipeline()
    {
        (string, string)[] sources =
        [
            ("rows", """{ "kind": "grid", "provider": "asking" }"""), ("own", """{ "kind": "grid", "provider": "asking", "parameters": { "permission": "Own.View" } }"""), ("plain", """{ "kind": "grid", "provider": "plain" }"""),
            ("middle", $$"""{ "kind": "grid", "provider": "rows-pipeline", "parameters": { "source": "rows", {{Stages}} } }"""),
            ("page", """{ "kind": "grid", "provider": "rows-pipeline", "permission": "Shop.View", "parameters": { "source": "middle", "permission": "Shop.View", "stages": [ { "join": { "source": "own", "match": { "id": "id" }, "columns": { "a": "id" } } }, { "join": { "source": "plain", "match": { "id": "id" }, "columns": { "b": "id" } } } ] } }"""),
        ];
        var (status, asking, plain) = await ReadAsync("page", "Shop.View", sources);
        Assert.Equal(DataStatus.Ok, status);
        Assert.Equal(["Shop.View", "Own.View"], asking.Under);   // what a source names itself stays
        Assert.All(plain.Under, Assert.Null);

        Assert.Equal([null], (await ReadAsync("rows", "Shop.View", sources)).Asking.Under);   // asked directly: no permission, so the model's own readers only
        Assert.Equal([null], (await ReadAsync("middle", "Shop.View", sources)).Asking.Under);
        var refused = await ReadAsync("page", "Other.View", sources);
        Assert.Equal(DataStatus.Forbidden, refused.Status);
        Assert.Empty(refused.Asking.Under);
    }

    [Fact]
    public async Task Rows_read_under_one_permission_are_not_kept_for_a_part_without_it()
    {
        var (_, asking, _) = await ReadAsync("page", "Shop.View", ("rows", """{ "kind": "grid", "provider": "asking" }"""),
            ("inner", $$"""{ "kind": "grid", "provider": "rows-pipeline", "parameters": { "source": "rows", "permission": "Shop.View", {{Stages}} } }"""),
            ("page", """{ "kind": "grid", "provider": "rows-pipeline", "parameters": { "source": "inner", "stages": [ { "join": { "source": "rows", "match": { "id": "id" }, "columns": { "a": "id" } } } ] } }"""));
        Assert.Equal(["Shop.View", null], asking.Under);
    }

    [Fact]
    public void The_permission_of_a_pipeline_and_of_an_aggregate_is_checked_when_it_is_saved()
    {
        static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
        Assert.Empty(new RowsPipelineProvider(null!).ValidateParameters(Obj($$"""{ "source": "a", "permission": "Shop.View", {{Stages}} }""")));
        Assert.Equal(["/permission"], new RowsPipelineProvider(null!).ValidateParameters(Obj($$"""{ "source": "a", "permission": "shop", {{Stages}} }""")).Select(e => e.Pointer));
        Assert.Contains(new RecordAggregateProvider(null!).ValidateParameters(Obj("""{ "model": "a.b", "permission": "shop" }""")), e => e.Pointer == "/permission");
    }

    // ---------------------------------------------------------------- the shipped models

    private static readonly Dictionary<string, string?> Own = new(StringComparer.Ordinal)
    {
        ["assets.equipment-class"] = "MaintenanceMasterData.View",
        ["maintenance.activity"] = "MaintenanceMasterData.View",
        ["maintenance.failure-mode"] = "MaintenanceMasterData.View",
        ["maintenance.failure-cause"] = "MaintenanceMasterData.View",
        ["maintenance.failure-effect"] = "MaintenanceMasterData.View",
        ["maintenance.failure-consequence"] = "MaintenanceMasterData.View",
        ["maintenance.strategy-type"] = "MaintenanceStrategy.View",
        ["maintenance.strategy"] = "MaintenanceStrategy.View",
        ["maintenance.strategy-assignment"] = "MaintenanceStrategy.View",
        ["maintenance.strategy-history"] = "MaintenanceStrategy.View",
        ["assets.equipment-criticality"] = "EquipmentCriticality.View",
        ["reliability.condition-point"] = "Reliability.View",
        ["reliability.condition-reading"] = "Reliability.View",
        ["reliability.ai-insight"] = "Reliability.View",
        ["reliability.engineering-relationship"] = "Relationship.View",
        ["reliability.rcm-recommendation"] = "Reliability.View",
        ["reliability.failure-record"] = "Reliability.View",
        ["reliability.predictive-model"] = "Reliability.View",
        ["reliability.predictive-result"] = "Reliability.View",
        ["reliability.criticality-assessment"] = "CriticalityAssessment.View",
        ["reliability.criticality-evidence"] = "CriticalityAssessment.View",
        ["reliability.fmea-analysis"] = "RCMFMEA.View",
        ["reliability.fmea-item"] = "RCMFMEA.View",
        ["reliability.rcm-analysis"] = "RCMFMEA.View",
        ["reliability.rcm-decision"] = "RCMFMEA.View",
        ["vdr.item"] = "VDR.View",
        ["work.maintenance-history"] = null,
        ["work.pm-plan"] = "MaintenancePlan.View",
    };

    public static TheoryData<string> Models => new(Own.Keys);

    [Theory]
    [MemberData(nameof(Models))]
    public void The_model_gives_its_rows_to_the_readers_of_one_permission(string model)
    {
        var rules = ShippedDefinitions.ContainerPayload("model", model)["access"]!["rowAccess"]!["rules"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.Equal(Own[model] is { } own ? [own] : [], rules.Select(r => (string?)r["permission"]).OfType<string>());
        Assert.All(rules.Where(r => r["roles"] is not null), r => Assert.Equal("SystemAdmin", (string?)Assert.Single(r["roles"]!.AsArray())));
    }

    /// <summary>Every shipped source and step that reads one of these models under another permission names it; a source without a permission of its own is read by pipelines that name theirs.</summary>
    [Fact]
    public void Every_part_that_reads_these_models_under_another_permission_names_it()
    {
        var parts = new[] { "module", "model", "flow", "screen" }.Select(k => Path.Combine(ShippedDefinitions.Folder, k, "core")).Where(Directory.Exists).SelectMany(f => Directory.GetFiles(f, "*.json"))
            .Select(f => ShippedDefinitions.Members(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(f)!)!), Path.GetFileNameWithoutExtension(f))).ToList();
        Dictionary<string, JsonObject> Of(string section) => parts.SelectMany(p => p[section] as JsonObject ?? []).ToDictionary(s => s.Key, s => (JsonObject)(s.Value!["payload"] ?? s.Value)!, StringComparer.Ordinal);
        var sources = Of("sources");
        var wrong = new List<string>();
        var read = 0;
        void Check(JsonNode? part, string? type, string? permission, string where)
        {
            if (where == "work-order-workflow-action" && (string?)part?["permission"] == "WorkOrder.FinalApprove") return;   // written at the close only, under the right of that step
            if (where == "ai-insights-planned-vendor-documents") return;   // SCRUM-1342: the delay figures count only the vendor documents the reader may open
            if (where is "condition-point-choices" or "condition-reading-choices") return;   // the form asks Reliability.Edit, its choices also the right to see them
            if (where == "numbering-vdr-rows") return;   // the numbering page has always asked VDR.Edit for the page and VDR.View for its rows
            if (type is null || permission is null || !Own.TryGetValue(type, out var own) || own == permission) return;
            read++;
            if ((string?)part!["permission"] != permission && (bool?)part["allRows"] != true && (bool?)part["everyRow"] != true) wrong.Add($"{where} reads {type} without {permission}");
        }
        IEnumerable<string> Base(string key) => sources.GetValueOrDefault(key) is { } s && (string?)s["provider"] == RowsPipelineProvider.ProviderKey
            ? new[] { (string?)s["parameters"]!["source"] }.Concat(s["parameters"]!["stages"]!.AsArray().Select(x => (string?)(x!["join"] ?? x["union"])?["source"])).OfType<string>().SelectMany(x => Base(x).Prepend(x)) : [];

        foreach (var (key, source) in sources)
        {
            var (permission, parameters) = ((string?)source["permission"], source["parameters"] as JsonObject);
            if (parameters is null) continue;
            foreach (var count in (parameters["counts"] as JsonArray ?? []).OfType<JsonObject>())
                if (permission is null && (string?)count["model"] is { } counted && Own.ContainsKey(counted) && (bool?)count["everyRow"] != true) wrong.Add($"{key}, count {count["name"]}: a source without a permission counts closed rows");
                else Check(count, (string?)count["model"], permission, $"{key}, count {count["name"]}");
            foreach (var asked in (parameters["stages"] as JsonArray ?? []).Select(s => (s!["join"] ?? s["union"])?["read"]).OfType<JsonObject>())
                Check(parameters, (string?)asked["model"], permission, key);   // a model a stage reads itself is read under the permission of the pipeline
            if (parameters["model"] is JsonValue type) Check(parameters, (string)type!, permission, key);
            else foreach (var b in Base(key).Distinct().Where(b => sources[b]["permission"] is null && sources[b]["parameters"]?["model"] is JsonValue)) Check(parameters, (string?)sources[b]["parameters"]!["model"], permission, $"{key} over {b}");
        }
        foreach (var (key, action) in Of("actions"))
            foreach (var step in (action["parameters"]?["steps"] as JsonArray ?? []).OfType<JsonObject>())
                if ((string?)step["handler"] is "record.read" or "record.update" or "record.update-where" or "workflow.start" or "workflow.transition") Check(step["parameters"], (string?)step["parameters"]!["model"], (string?)action["permission"], key);
                else if ((string?)step["handler"] == "record.createFrom") Check(step["parameters"]!["source"], (string?)step["parameters"]!["source"]!["model"], (string?)action["permission"], key);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(read > 60, $"Only {read} parts were found.");
    }
}
