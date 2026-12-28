using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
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
    private const string Requisition = "supply.material-requisition", Item = "supply.mr-item", Demand = "supply.demand", Tender = "supply.tender", Rule = "supply.po-authority-rule",
        Part = "supply.material-part", Catalogue = "supply.catalogue-part", Order = "supply.purchase-order";

    private sealed class Grants(params (string Role, string Permission)[] grants) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || grants.Any(g => g.Permission == permission && roles.Contains(g.Role)));
    }

    private static readonly IServiceProvider Services = new ServiceCollection()
        .AddSingleton<IDefinitionAccess>(new Grants(("Engineer", "MaterialRequisition.View"), ("Buyer", "PreProcurement.Edit"), ("Buyer", "PreProcurement.View"), ("Orders", "PurchaseOrder.Create")))
        .AddSingleton<IDefinitionStore, Shipped>().AddSingleton<RecordTypeRegistry>().BuildServiceProvider();

    private static JsonObject Payload(string key) => ShippedDefinitions.Members("model", key);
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
        foreach (var (good, bad) in new[] { ("Shop.Edit", "edit it"), ("Shop.View", ""), ("Shop.View|Shop.Edit", "Shop.View|") })
        {
            Assert.DoesNotContain(new RecordReadAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{good}}" }""")), e => e.Pointer == "/permission");
            Assert.Contains(new RecordReadAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{bad}}" }""")), e => e.Pointer == "/permission");
            Assert.DoesNotContain(new RecordOptionsProvider(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{good}}" }""")), e => e.Pointer == "/permission");
            Assert.Contains(new RecordOptionsProvider(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{bad}}" }""")), e => e.Pointer == "/permission");
            var update = (string p) => new RecordUpdateAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "map": { "a": "b" }, "permission": "{{p}}" }"""));
            Assert.DoesNotContain(update(good), e => e.Pointer == "/permission");
            Assert.Contains(update(bad), e => e.Pointer == "/permission");
            var delete = (string p) => new RecordDeleteAction(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.line", "permission": "{{p}}" }"""));   // SCRUM-1350
            Assert.DoesNotContain(delete(good), e => e.Pointer == "/permission");
            Assert.Contains(delete(bad), e => e.Pointer == "/permission");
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
    [InlineData("supply.procurement-package", "ProcurementPackage.View")]
    [InlineData("supply.procurement-approval", "ProcurementPackage.View")]
    [InlineData("supply.procurement-communication", "ProcurementPackage.View")]
    [InlineData("supply.procurement-communication-response", "ProcurementPackage.View")]
    [InlineData("supply.vendor", "Vendors.View")]
    [InlineData("supply.contract", "Contracts.View")]
    [InlineData(Catalogue, "roles")]
    [InlineData(Rule, "roles")]
    [InlineData("supply.contract-approval-rule", "roles")]
    public void The_model_gives_its_rows_to_its_own_readers_only(string model, string rule)
    {
        Assert.Equal(rule, Assert.Single(Rules(Payload(model))!));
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

    /// <summary>
    /// "everyone": ["read"] only lets the model's own sources and steps read, each with its right. Without a row rule it also opens the derived addresses (/api/m/..., /d/m....) to every signed-in user,
    /// so such a model turns them off ("derived": "none"). SCRUM-1372 closed the last seven; there is no exception.
    /// </summary>
    [Fact]
    public void A_model_every_user_may_read_has_a_row_rule_or_no_derived_reads()
    {
        static bool Has(JsonNode? access, string list) => access?[list] is JsonArray verbs && verbs.Any(v => (string?)v == "read");
        var open = Directory.GetFiles(Path.Combine(ShippedDefinitions.Folder, "model", "core"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(k => Payload(k)["access"] is { } access && Has(access, "everyone") && !ModelDerivedOff.Of(access.AsObject()).Contains("read") && access["rowAccess"] is null).ToList();
        Assert.True(open.Count == 0, "Add \"read\" to derivedOff (or a rowAccess) of: " + string.Join(", ", open));
    }

    /// <summary>A model may name permissions its module has (SCRUM-1420) in place of its own. It names all four then: one left out would be a right of the model's own, which nobody holds.</summary>
    [Fact]
    public void A_model_that_names_its_permissions_names_all_four()
        => Assert.All(Directory.GetFiles(Path.Combine(ShippedDefinitions.Folder, "model", "core"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(k => Payload(k) is var p && p["access"]?["permissions"] is not null && p["model"]?["legacy"] is null),
            k => Assert.Equal(["create", "delete", "edit", "read"], Payload(k)["access"]!["permissions"]!.AsObject().Select(p => p.Key).Order(StringComparer.Ordinal)));

    [Theory]
    [InlineData(Demand)]
    [InlineData(Order)]
    [InlineData(Requisition)]
    [InlineData(Tender)]
    [InlineData("supply.tender-invitation-dispatch")]
    [InlineData("supply.procurement-communication")]
    [InlineData("warehouse.irn-line")]
    public async Task A_part_that_reads_another_modules_rows_names_its_own_permission_and_only_that_part_reads_them(string model)
    {
        var folder = Path.Combine(ShippedDefinitions.Folder, "model", "core");
        var payload = Payload(model);
        var read = 0;
        var named = new HashSet<string>(StringComparer.Ordinal);   // the permissions the steps of the action asked before this one: a step that names one refuses everybody else
        async Task Check(JsonObject part, string? permission, string where, string? type = null)
        {
            type ??= (string?)part["recordType"];
            if (permission is null || type is null || !File.Exists(Path.Combine(folder, type + ".json")) || (bool?)part["everyRow"] == true) return;
            if (Rules(Payload(type)) is not { } rules || rules.Any(r => r != "roles" && ModuleOf(r) == ModuleOf(permission)))
            {
                if ((string?)part["permission"] is { } asked) named.Add(asked);
                return;
            }
            if (Payload(type)["access"]!["rowAccess"]!["rules"]!.AsArray().Any(r => (bool?)r!["everyone"] == true)) return;   // its own rules decide row by row for every reader (a letter)
            read++;
            if (part["permission"] is null && Type(type).Grants.Any(g => g.Permission == permission)) { await Granted(part, type, permission, where); return; }
            Assert.True((string?)part["permission"] is { } reads && (reads == permission || named.Contains(reads)), $"{where} reads {type} without the permission {permission}.");
            permission = (string)part["permission"]!;
            var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Grants(("Reader", permission))).AddSingleton<IDefinitionStore, Shipped>().AddSingleton<RecordTypeRegistry>().BuildServiceProvider();
            var bound = await RecordAccess.RowsForAsync(services, Type(type), null, ["Reader"], default);
            Assert.True(Rows(bound!, "Reader") == "1 = 0", $"A holder of {permission} reads {type} directly.");   // the list, the record, the options: no row
            Assert.Null(Rows((await RecordAccess.ReaderAsync(services, Type(type), permission, ["Reader"], default))!, "Reader"));   // the part: its rows
        }
        // SCRUM-1398: the model itself grants the permission the fields of the source (access.grants): the holder reads the source and not the rows, and nobody reads it without the permission
        async Task Granted(JsonObject source, string type, string permission, string where)
        {
            static IServiceProvider Holds(params (string Role, string Permission)[] held)
                => new ServiceCollection().AddSingleton<IDefinitionAccess>(new Grants(held)).AddSingleton<IDefinitionStore, Shipped>().AddSingleton<RecordTypeRegistry>().BuildServiceProvider();
            var asked = source.ToDictionary(p => p.Key, p => p.Value is JsonValue v && v.TryGetValue<string>(out var text) ? text : p.Value?.ToJsonString(), StringComparer.Ordinal);
            Assert.True((await RecordFieldGrants.GateAsync(Holds(("Reader", permission)), asked, ["Reader"], default)).May, $"{where} reads more of {type} than the model grants to {permission}.");
            var other = await RecordFieldGrants.GateAsync(Holds(), asked, ["Reader"], default);
            Assert.True(!other.May || Rows(other.Type!, "Reader") == "1 = 0", $"{where} reads rows of {type} without {permission}.");
            Assert.True(Rows((await RecordAccess.RowsForAsync(Holds(("Reader", permission)), Type(type), null, ["Reader"], default))!, "Reader") == "1 = 0", $"A holder of {permission} reads {type} directly.");
        }
        async Task Lookups(JsonNode? lookups, string? of, string? permission, string where)
        {
            if (of is null || !File.Exists(Path.Combine(folder, of + ".json"))) return;
            var fields = Payload(of)["fields"]!.AsArray();
            foreach (var l in (lookups as JsonArray ?? []).OfType<JsonObject>().Where(l => !RecordLookups.UnderGrid(l)))   // labelAccess "grid": read under the permission of the source
                if ((string?)fields.FirstOrDefault(f => (string?)f!["slug"] == (string?)l["field"])?["target"] is { } target
                    && !ModelLabelWith.Covers(Type(of).Field((string)l["field"]!), Type(target), RecordFieldGrants.LookupNames(l, Type(target)).ToList()))   // the model gives this label with its own right
                    await Check(l, permission, $"{where}, lookup {l["name"]}", target);
        }
        foreach (var (key, action) in payload["actions"]?.AsObject() ?? [])
        {
            named.Clear();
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
        foreach (var (key, source) in payload["sources"]?.AsObject() ?? [])
        {
            if (source!["payload"]!["parameters"] is not JsonObject parameters || (string?)source["payload"]!["provider"] is not ("record" or "record-options")) continue;
            var permission = (string?)source["payload"]!["permission"];
            named.Clear();
            await Check(parameters, permission, key);
            await Lookups(parameters["lookups"], (string?)parameters["recordType"], permission, key);
            foreach (var count in (parameters["counts"] as JsonArray ?? []).OfType<JsonObject>()) await Check(count, permission, $"{key}, count {count["name"]}");
        }
        Assert.True(read > 0);
    }

    /// <summary>SCRUM-1398: the maintenance roles of a team are offered as "role (discipline)"; the discipline shows to who its model grants the name, and is left out for another reader.</summary>
    [Theory]
    [InlineData("Team.View", true)]
    [InlineData("Crew.View", false)]
    public async Task A_choice_shows_the_label_of_a_looked_up_row_to_who_may_read_it(string permission, bool shown)
    {
        var source = ShippedDefinitions.Payload("data-source", "team-maintenance-roles")["parameters"]!;
        var holder = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Grants(("Reader", permission))).AddSingleton<IDefinitionStore, Shipped>().AddSingleton<RecordTypeRegistry>().BuildServiceProvider();
        ShippedModels.Bound("organization.discipline");
        var labels = await RecordOptionLabels.SqlAsync(holder, ShippedModels.Bound((string)source["recordType"]!), (string)source["label"]!, new HashSet<string>(), ["Reader"], "en", default);
        Assert.Equal(["name", "discipline.name"], labels.Keys);
        Assert.NotEqual(RecordOptionLabels.Unseen, labels["name"]);
        Assert.Equal(shown, labels["discipline.name"] != RecordOptionLabels.Unseen);
    }

    // ---------------------------------------------------------------- workflow.start, run

    private sealed class Shipped : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(ShippedDefinitions.Exists(kind, key) ? new PublishedDefinition(kind, key, "core", 1, ShippedDefinitions.Payload(kind, key).ToJsonString(), key) : null);
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishedDefinition>>([]);
    }

    /// <summary>The shipped workflow.start step of the action, asked for a user who holds <paramref name="permission"/>: a receipt with a held line, an issued requisition, a submitted order.</summary>
    [Theory]
    [InlineData("warehouse.irn", "irn-approve", "IRN.View", ShippedFlows.IrnHoldResolution)]
    [InlineData(Requisition, "mr-change-status", "MaterialRequisition.Edit", ShippedFlows.PreProcurement)]
    [InlineData(Order, "po-submit", "PurchaseOrder.Edit", ShippedFlows.PurchaseOrderApproval)]
    [InlineData(Order, "po-route", "PurchaseOrder.Edit", ShippedFlows.PurchaseOrderApproval)]
    public async Task The_shipped_start_step_is_open_to_a_user_with_the_right_of_the_action(string model, string action, string permission, string flow)
    {
        var payload = Payload(model)["actions"]![action]!["payload"]!;
        Assert.Equal(permission, (string)payload["permission"]!);
        var step = payload["parameters"]!["steps"]!.AsArray().Single(s => (string)s!["handler"]! == "workflow.start")!;
        if (action == "irn-approve") Assert.Equal("number(steps.holds.open) > 0", (string)step["when"]!);   // only with a held line

        Assert.Equal(flow, (string)step["parameters"]!["flow"]!);

        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore, Shipped>().AddSingleton<RecordTypeRegistry>()
            .AddSingleton<IDefinitionAccess>(new Grants(("Reader", permission)))
            .AddScoped(_ => new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(new OneRowConnection()).Options)).BuildServiceProvider();
        using (var scope = services.CreateScope())   // the columns of the adopted model, as the start of the application resolves them
        {
            var record = (await services.GetRequiredService<RecordTypeRegistry>().GetAsync((string)step["parameters"]!["recordType"]!, default))!;
            Assert.Empty(ModelAdoptions.Register(record, EntityCatalog.Default(), scope.ServiceProvider.GetRequiredService<PEMSDbContext>().Model));
        }
        var start = new WorkflowStartAction(services.GetRequiredService<IServiceScopeFactory>());
        ActionInvocation By(string role) => new(new Dictionary<string, string?> { ["recordId"] = "7" }, "en", [role], null, (JsonObject)step["parameters"]!);

        Assert.False((await start.ExecuteAsync(By("Stranger"), default)).Ok);   // no right on the model: not found, or refused by the named permission
        Assert.True(await start.MayAsync(By("Reader"), default));
    }

    /// <summary>The release of an inspection asks both rights, as the page service did: the right to see the order (the action) and the right to approve a receipt (its first step).</summary>
    [Fact]
    public async Task Releasing_an_inspection_asks_for_the_order_and_for_the_receipt_approval()
    {
        var payload = Payload("supply.po-line")["actions"]!["po-release-inspection"]!["payload"]!;
        Assert.Equal("PurchaseOrder.View", (string)payload["permission"]!);
        var first = payload["parameters"]!["steps"]![0]!;
        Assert.Equal("record.read", (string)first["handler"]!);
        Assert.Null(first["when"]);
        var asked = (string)first["parameters"]!["permission"]!;
        Assert.Equal("IRN.Approve", asked);
        Assert.Null(await RecordAccess.ReaderAsync(Services, Type("supply.po-line"), asked, ["Orders"], default));   // refused without it
    }

    /// <summary>The order form lists the contract numbers to everybody who may make an order, also without the right to open the contracts.</summary>
    [Fact]
    public async Task The_contracts_of_the_order_form_are_read_under_the_right_to_make_an_order()
    {
        var p = Payload(Order)["sources"]!["po-contracts"]!["payload"]!["parameters"]!;
        Assert.Equal(("supply.contract", "id", "contract-no", false), ((string)p["recordType"]!, (string)p["value"]!, (string)p["label"]!, (bool)p["activeOnly"]!));
        Assert.Null(Rows((await RecordAccess.ReaderAsync(Services, Type("supply.contract"), (string)p["permission"]!, ["Orders"], default))!, "Orders"));
        Assert.Equal("1 = 0", Rows((await RecordAccess.RowsForAsync(Services, Type("supply.contract"), null, ["Orders"], default))!, "Orders"));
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
        var page = ShippedDefinitions.Text("page", "pre-procurement");
        Assert.Contains("\"key\": \"requisition\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("requisitionNumber", page, StringComparison.Ordinal);   // a saved view of the queue names the columns by these keys
    }
}
