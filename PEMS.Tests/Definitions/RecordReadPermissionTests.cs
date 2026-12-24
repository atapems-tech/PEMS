using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.WorkflowPlatform.Interfaces;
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
    private const string Requisition = "supply.material-requisition", Item = "supply.mr-item", Demand = "supply.demand", Tender = "core.tender", Rule = "core.po-authority-rule",
        Part = "supply.material-part", Catalogue = "supply.catalogue-part", Order = "core.purchase-order";

    private sealed class Grants(params (string Role, string Permission)[] grants) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || grants.Any(g => g.Permission == permission && roles.Contains(g.Role)));
    }

    private static readonly IServiceProvider Services = new ServiceCollection()
        .AddSingleton<IDefinitionAccess>(new Grants(("Engineer", "MaterialRequisition.View"), ("Buyer", "PreProcurement.Edit"), ("Buyer", "PreProcurement.View"), ("Orders", "PurchaseOrder.Create")))
        .AddSingleton<IDefinitionStore, Shipped>().AddSingleton<RecordTypeRegistry>().BuildServiceProvider();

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
    /// so such a model turns them off ("derivedOff": "read"). SCRUM-1372 closed the last seven; there is no exception.
    /// </summary>
    [Fact]
    public void A_model_every_user_may_read_has_a_row_rule_or_no_derived_reads()
    {
        static bool Has(JsonNode? access, string list) => access?[list] is JsonArray verbs && verbs.Any(v => (string?)v == "read");
        var open = Directory.GetFiles(Path.Combine(ShippedDefinitions.Folder, "model", "core"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(k => Payload(k)["access"] is { } access && Has(access, "everyone") && !Has(access, "derivedOff") && access["rowAccess"] is null).ToList();
        Assert.True(open.Count == 0, "Add \"read\" to derivedOff (or a rowAccess) of: " + string.Join(", ", open));
    }

    /// <summary>"permissions" under access is read for a record type only (a model that says "legacy"). On any other model it does nothing, and its writes would ask a right nobody holds.</summary>
    [Fact]
    public void Only_a_record_type_keeps_its_rights_in_access_permissions()
        => Assert.Empty(Directory.GetFiles(Path.Combine(ShippedDefinitions.Folder, "model", "core"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(k => Payload(k) is var p && p["access"]?["permissions"] is not null && p["model"]?["legacy"] is null));

    [Theory]
    [InlineData(Demand)]
    [InlineData(Order)]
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
            Assert.True((string?)part["permission"] is { } reads && (reads == permission || named.Contains(reads)), $"{where} reads {type} without the permission {permission}.");
            permission = (string)part["permission"]!;
            var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Grants(("Reader", permission))).AddSingleton<IDefinitionStore, Shipped>().AddSingleton<RecordTypeRegistry>().BuildServiceProvider();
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

    // ---------------------------------------------------------------- workflow.start, run

    private sealed class Shipped : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(ShippedDefinitions.Exists(kind, key) ? new PublishedDefinition(kind, key, "core", 1, ShippedDefinitions.Payload(kind, key).ToJsonString(), key) : null);
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PublishedDefinition>>([]);
    }

    /// <summary>A connection that answers without a server: a query returns one row of empty columns, a row access question is true unless its condition lets nobody through.</summary>
    private sealed class OneRowConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        [AllowNull] public override string ConnectionString { get; set; } = "";
        public override string Database => "";
        public override string DataSource => "";
        public override string ServerVersion => "16.0";
        public override ConnectionState State => _state;
        public override void ChangeDatabase(string databaseName) { }
        public override void Open() => _state = ConnectionState.Open;
        public override void Close() => _state = ConnectionState.Closed;
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
        protected override DbCommand CreateDbCommand() => new Command { Connection = this };

        private sealed class Command : DbCommand
        {
            private readonly Microsoft.Data.SqlClient.SqlCommand _parameters = new();   // only its parameter list is used
            [AllowNull] public override string CommandText { get; set; } = "";
            public override int CommandTimeout { get; set; }
            public override CommandType CommandType { get; set; } = CommandType.Text;
            public override bool DesignTimeVisible { get; set; }
            public override UpdateRowSource UpdatedRowSource { get; set; }
            protected override DbConnection? DbConnection { get; set; }
            protected override DbParameterCollection DbParameterCollection => _parameters.Parameters;
            protected override DbTransaction? DbTransaction { get; set; }
            public override void Cancel() { }
            public override void Prepare() { }
            public override int ExecuteNonQuery() => throw new NotSupportedException(CommandText);
            public override object? ExecuteScalar() => CommandText.Contains("1 = 0", StringComparison.Ordinal) ? 0 : 1;
            protected override DbParameter CreateDbParameter() => new Microsoft.Data.SqlClient.SqlParameter();
            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
            {
                var table = new DataTable();
                foreach (var _ in CommandText[..CommandText.IndexOf(" FROM ", StringComparison.Ordinal)].Split(", ")) table.Columns.Add();
                table.Rows.Add(table.NewRow());
                return table.CreateDataReader();
            }
        }
    }

    /// <summary>The shipped workflow.start step of the action, run for a user who holds <paramref name="permission"/>: a receipt with a held line, an issued requisition, a submitted order.</summary>
    [Theory]
    [InlineData("warehouse.irn", "irn-approve", "IRN.View", "IrnHold")]
    [InlineData(Requisition, "mr-change-status", "MaterialRequisition.Edit", "ProcurementDemand")]
    [InlineData(Order, "po-submit", "PurchaseOrder.Edit", "PurchaseOrder")]
    [InlineData(Order, "po-route", "PurchaseOrder.Edit", "PurchaseOrder")]
    public async Task The_shipped_start_step_starts_the_flow_for_a_user_with_the_right_of_the_action(string model, string action, string permission, string objectType)
    {
        var payload = Payload(model)["actions"]![action]!["payload"]!;
        Assert.Equal(permission, (string)payload["permission"]!);
        var step = payload["parameters"]!["steps"]!.AsArray().Single(s => (string)s!["handler"]! == "workflow.start")!;
        if (action == "irn-approve") Assert.Equal("number(steps.holds.open) > 0", (string)step["when"]!);   // only with a held line

        var runtime = new FakeWorkflowRuntime();
        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore, Shipped>().AddSingleton<RecordTypeRegistry>().AddSingleton<IWorkflowRuntime>(runtime)
            .AddSingleton<IDefinitionAccess>(new Grants(("Reader", permission)))
            .AddScoped(_ => new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(new OneRowConnection()).Options))
            .AddScoped<IWorkflowBindingService>(s => new PEMS.WorkflowPlatform.Services.WorkflowBindingService(s.GetRequiredService<PEMSDbContext>())).BuildServiceProvider();
        using (var scope = services.CreateScope())   // the columns of the adopted model, as the start of the application resolves them
        {
            var record = (await services.GetRequiredService<RecordTypeRegistry>().GetAsync((string)step["parameters"]!["recordType"]!, default))!;
            Assert.Empty(ModelAdoptions.Register(record, EntityCatalog.Default(), scope.ServiceProvider.GetRequiredService<PEMSDbContext>().Model));
        }
        var start = new WorkflowStartAction(services.GetRequiredService<IServiceScopeFactory>());
        ActionInvocation By(string role) => new(new Dictionary<string, string?> { ["recordId"] = "7" }, "en", [role], null, (JsonObject)step["parameters"]!);

        Assert.False((await start.ExecuteAsync(By("Stranger"), default)).Ok);   // no right on the model: not found, or refused by the named permission
        Assert.Null(await runtime.GetInstanceAsync(objectType, 7));
        var outcome = await start.ExecuteAsync(By("Reader"), default);
        Assert.True(outcome.Ok, outcome.FormError?.ToString());
        Assert.Equal("Running", (await runtime.GetInstanceAsync(objectType, 7))!.Status);
    }

    /// <summary>The release of an inspection asks both rights, as the page service did: the right to see the order (the action) and the right to approve a receipt (its first step).</summary>
    [Fact]
    public async Task Releasing_an_inspection_asks_for_the_order_and_for_the_receipt_approval()
    {
        var payload = Payload("core.po-line")["actions"]!["po-release-inspection"]!["payload"]!;
        Assert.Equal("PurchaseOrder.View", (string)payload["permission"]!);
        var first = payload["parameters"]!["steps"]![0]!;
        Assert.Equal("record.read", (string)first["handler"]!);
        Assert.Null(first["when"]);
        var asked = (string)first["parameters"]!["permission"]!;
        Assert.Equal("IRN.Approve", asked);
        Assert.Null(await RecordAccess.ReaderAsync(Services, Type("core.po-line"), asked, ["Orders"], default));   // refused without it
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
        var page = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.pre-procurement.json"));
        Assert.Contains("\"key\": \"requisition\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("requisitionNumber", page, StringComparison.Ordinal);   // a saved view of the queue names the columns by these keys
    }
}
