using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1364: a part that reads the rows of another module's model names the permission it reads them under (<c>permission</c> on record.read, record.createFrom source, workflow.start,
/// workflow.transition, a record grid, record-options and a lookup), so the model gives its rows to its own readers only. The shipped requisition, tender, demand, part and authority rule models
/// have no rule for another module, and every part that reads them across a module names the permission its own action or source asks.
/// </summary>
public sealed class RecordReadPermissionTests
{
    private const string Requisition = "supply.material-requisition", Item = "supply.mr-item", Demand = "supply.demand", Tender = "core.tender", Rule = "core.po-authority-rule",
        Part = "supply.material-part", Catalogue = "supply.catalogue-part", Order = "core.purchase-order";

    private sealed class Grants(params (string Role, string Permission)[] grants) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || grants.Any(g => g.Permission == permission && roles.Contains(g.Role)));
    }

    private static readonly IServiceProvider Services = new ServiceCollection()
        .AddSingleton<IDefinitionAccess>(new Grants(("Engineer", "MaterialRequisition.View"), ("Buyer", "PreProcurement.Edit"), ("Buyer", "PreProcurement.View"), ("Orders", "PurchaseOrder.Create"))).BuildServiceProvider();

    private static JsonObject Payload(string key) => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "model", "core", key + ".json")))!["payload"]!;
    private static RecordType Type(string key) => ModelRecords.Parse(key[..key.IndexOf('.')], key[(key.IndexOf('.') + 1)..], ShippedDefinitions.Payload("model", key).ToJsonString());
    private static string? Rows(RecordType type, string role) => RecordRowAccess.Condition(type, [role], "sara", _ => "@p");

    // ---------------------------------------------------------------- the engine

    [Fact]
    public async Task A_part_without_a_permission_reads_the_rows_of_the_models_own_readers()
    {
        var type = Type(Requisition);
        Assert.Null(Rows((await RecordAccess.RowsForAsync(Services, type, null, ["Engineer"], default))!, "Engineer"));   // every row
        Assert.Equal("1 = 0", Rows((await RecordAccess.RowsForAsync(Services, type, null, ["Buyer"], default))!, "Buyer"));   // none
        // why every step binds the type first: unbound, a rule for a permission lets nobody through (workflow.start and the source of record.createFrom did not bind it)
        Assert.Equal("1 = 0", Rows(type, "Engineer"));
    }

    [Fact]
    public async Task A_named_permission_opens_the_rows_to_its_holders_for_that_part_only()
    {
        var type = Type(Requisition);
        var buyer = await RecordAccess.ReaderAsync(Services, type, "PreProcurement.Edit", ["Buyer"], default);
        Assert.Null(Rows(buyer!, "Buyer"));
        Assert.NotNull(buyer!.Gates);   // the gates of the model still decide
        Assert.Null(await RecordAccess.ReaderAsync(Services, type, "PreProcurement.Edit", ["Engineer"], default));   // not held: refused, also for a reader of the model
        Assert.Null(await RecordAccess.RowsForAsync(Services, type, "PreProcurement.Edit", ["Nobody"], default));
        Assert.NotNull(type.RowAccess);   // the shared type is not changed
    }

    [Fact]
    public void The_permission_is_checked_when_the_definition_is_saved()
    {
        static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
        foreach (var (good, bad) in new[] { ("Shop.Edit", "edit it"), ("Shop.View", "") })
        {
            Assert.DoesNotContain(new RecordReadAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{good}}" }""")), e => e.Pointer == "/permission");
            Assert.Contains(new RecordReadAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{bad}}" }""")), e => e.Pointer == "/permission");
            Assert.DoesNotContain(new RecordOptionsProvider(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{good}}" }""")), e => e.Pointer == "/permission");
            Assert.Contains(new RecordOptionsProvider(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{bad}}" }""")), e => e.Pointer == "/permission");
            var update = (string p) => new RecordUpdateAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "map": { "a": "b" }, "permission": "{{p}}" }"""));
            Assert.DoesNotContain(update(good), e => e.Pointer == "/permission");
            Assert.Contains(update(bad), e => e.Pointer == "/permission");
            Assert.Contains(new RecordUpdateWhereAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "where": { "a": 1 }, "set": { "b": "1" }, "permission": "{{bad}}" }""")), e => e.Pointer == "/permission");
            var counts = new List<DefinitionFieldError>();
            RecordReadColumns.Check(Obj($$"""{ "counts": [ { "name": "n", "recordType": "wq.item", "parent": "line", "permission": "{{bad}}" } ] }"""), ["a"], counts);
            Assert.Equal("/counts/0/permission", Assert.Single(counts).Pointer);
            var from = (string p) => new RecordCreateFromAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "map": { "a": "b" }, "source": { "recordType": "wq.item", "permission": "{{p}}" } }"""));
            Assert.DoesNotContain(from(good), e => e.Pointer.StartsWith("/source", StringComparison.Ordinal));
            Assert.Contains(from(bad), e => e.Pointer == "/source/permission");
            var errors = new List<DefinitionFieldError>();
            RecordLookups.Check(Obj($$"""{ "lookups": [ { "name": "x", "field": "a", "label": "code", "permission": "{{bad}}" } ] }"""), ["a"], "fields", errors);
            Assert.Equal("/lookups/0/permission", Assert.Single(errors).Pointer);
        }
    }

    // ---------------------------------------------------------------- the shipped models

    /// <summary>The permissions of the rules, and "roles" for a rule of roles; null when the model has no row access of its own.</summary>
    private static IReadOnlyList<string>? Rules(JsonObject payload)
        => (payload["access"]?["rowAccess"] as JsonObject)?["rules"] is not JsonArray rules || rules.All(r => r!["permission"] is null) && (string?)payload["access"]!["rowAccess"]!["default"] != "none" ? null
            : rules.Select(r => (string?)r!["permission"] ?? "roles").Distinct().ToList();

    private static string ModuleOf(string permission) => permission[..permission.IndexOf('.')];

    [Theory]
    [InlineData(Requisition, "MaterialRequisition.View")]
    [InlineData(Item, "MaterialRequisition.View")]
    [InlineData(Demand, "PreProcurement.View")]
    [InlineData(Part, "MaterialItem.View")]
    [InlineData("core.procurement-package", "ProcurementPackage.View")]
    [InlineData("core.procurement-approval", "ProcurementPackage.View")]
    [InlineData("core.procurement-communication", "ProcurementPackage.View")]
    [InlineData("core.procurement-communication-response", "ProcurementPackage.View")]
    [InlineData("core.vendor", "Vendors.View")]
    [InlineData("supply.contract", "Contracts.View")]
    [InlineData(Catalogue, "roles")]
    [InlineData(Rule, "roles")]
    [InlineData("supply.contract-approval-rule", "roles")]
    public void The_model_gives_its_rows_to_its_own_readers_only(string model, string rule)
    {
        Assert.Equal([rule], Rules(Payload(model))!);
        if (rule == "roles") Assert.Equal("SystemAdmin", (string)Assert.Single(Payload(model)["access"]!["rowAccess"]!["rules"]![0]!["roles"]!.AsArray())!);
    }

    /// <summary>
    /// A rule for a second module opens the rows of the model everywhere (its list, record, options, search and lookups) to every role with that right, and the surface goldens do not show it. A step
    /// or a source of the other module names its permission instead. The four models below were so on purpose before this rule.
    /// </summary>
    [Fact]
    public void No_model_gives_its_rows_to_the_holders_of_another_modules_permission()
    {
        string[] known = ["vdr.comment", "vdr.file", "vdr.hold-cycle", "warehouse.order-line"];
        var wide = Directory.GetFiles(Path.Combine(ShippedDefinitions.Folder, "model", "core"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(k => (Rules(Payload(k)) ?? []).Where(r => r != "roles").Select(ModuleOf).Distinct().Count() > 1).Except(known).ToList();
        Assert.True(wide.Count == 0, "Name the permission on the step, source or lookup that reads the rows, not in the rowAccess of: " + string.Join(", ", wide));
    }

    [Theory]
    [InlineData(Demand)]
    [InlineData(Order)]
    [InlineData("core.po-line")]
    [InlineData(Requisition)]
    [InlineData(Tender)]
    [InlineData("core.tender-invitation-dispatch")]
    [InlineData("core.procurement-communication")]
    [InlineData("warehouse.irn-line")]
    public async Task A_part_that_reads_another_modules_rows_names_its_own_permission_and_only_that_part_reads_them(string model)
    {
        var folder = Path.Combine(ShippedDefinitions.Folder, "model", "core");
        var payload = Payload(model);
        var read = 0;
        async Task Check(JsonObject part, string? permission, string where, string? type = null)
        {
            type ??= (string?)part["recordType"];
            if (permission is null || type is null || !File.Exists(Path.Combine(folder, type + ".json")) || (bool?)part["everyRow"] == true) return;
            if (Rules(Payload(type)) is not { } rules || rules.Any(r => r != "roles" && ModuleOf(r) == ModuleOf(permission))) return;
            read++;
            Assert.True((string?)part["permission"] == permission, $"{where} reads {type} without the permission {permission}.");
            var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Grants(("Reader", permission))).BuildServiceProvider();
            var bound = await RecordAccess.RowsForAsync(services, Type(type), null, ["Reader"], default);
            Assert.True(Rows(bound!, "Reader") == "1 = 0", $"A holder of {permission} reads {type} directly.");   // the list, the record, the options: no row
            Assert.Null(Rows((await RecordAccess.ReaderAsync(services, Type(type), permission, ["Reader"], default))!, "Reader"));   // the part: its rows
        }
        async Task Lookups(JsonNode? lookups, string? of, string? permission, string where)
        {
            if (of is null || !File.Exists(Path.Combine(folder, of + ".json"))) return;
            var fields = Payload(of)["fields"]!.AsArray();
            foreach (var l in (lookups as JsonArray ?? []).OfType<JsonObject>())
                if ((string?)fields.FirstOrDefault(f => (string?)f!["slug"] == (string?)l["field"])?["target"] is { } target) await Check(l, permission, $"{where}, lookup {l["name"]}", target);
        }
        foreach (var (key, action) in payload["actions"]!.AsObject())
        {
            var permission = (string?)action!["payload"]!["permission"];
            foreach (var step in (action["payload"]!["parameters"]?["steps"]?.AsArray() ?? []).OfType<JsonObject>())
            {
                if (step["parameters"] is not JsonObject parameters) continue;
                if ((string)step["handler"]! == "record.createFrom")
                {
                    await Check((JsonObject)parameters["source"]!, permission, key);
                    await Lookups(parameters["source"]!["lookups"], (string?)parameters["source"]!["recordType"], permission, key);
                }
                else if ((string)step["handler"]! is "record.read" or "record.update" or "record.update-where" or "workflow.start" or "workflow.transition") await Check(parameters, permission, key);
            }
        }
        foreach (var (key, source) in payload["sources"]!.AsObject())
        {
            if (source!["payload"]!["parameters"] is not JsonObject parameters || (string?)source["payload"]!["provider"] is not ("record" or "record-options")) continue;
            var permission = (string?)source["payload"]!["permission"];
            await Check(parameters, permission, key);
            await Lookups(parameters["lookups"], (string?)parameters["recordType"], permission, key);
            foreach (var count in (parameters["counts"] as JsonArray ?? []).OfType<JsonObject>()) await Check(count, permission, $"{key}, count {count["name"]}");
        }
        Assert.True(read > 0);
    }

    // ---------------------------------------------------------------- the queue

    [Theory]
    [InlineData("pre-procurement-queue")]
    [InlineData("pre-procurement-detail")]
    public void The_queue_keeps_the_column_requisition_with_the_number_and_labels_for_a_reader_of_the_queue(string source)
    {
        var p = Payload(Demand)["sources"]![source]!["payload"]!["parameters"]!;
        Assert.Equal("requisitionNumber", (string)p["as"]!["requisition"]!);
        Assert.Contains(p["fields"]!.AsArray(), f => f is JsonValue && (string)f! == "requisition");   // sent, not hidden: the second name replaces its value
        // the page showed these texts to every reader of the queue, whatever other rights they had
        Assert.All(p["lookups"]!.AsArray(), l => Assert.Equal("PreProcurement.View", (string)l!["permission"]!));
        var page = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.pre-procurement.json"));
        Assert.Contains("\"key\": \"requisition\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("requisitionNumber", page, StringComparison.Ordinal);   // a saved view of the queue names the columns by these keys
    }
}
