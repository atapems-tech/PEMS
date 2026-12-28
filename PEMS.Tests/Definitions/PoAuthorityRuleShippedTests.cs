using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the purchase-order authority table is the model supply.po-authority-rule (its list, form, rules and actions); the save, the list of rules and the list of approver
/// roles of the old service are gone. Spec tests on the shipped definition and on the generic inputs it uses: the rule root <c>holds</c>, a rule count whose where reads the saved record
/// (<c>param:field</c>) and the options provider <c>role-options</c>.
/// </summary>
public sealed class PoAuthorityRuleShippedTests
{
    private const string Model = "supply.po-authority-rule";

    private static JsonObject Flat() => ShippedDefinitions.Payload("model", Model);   // the flat payload the engines read

    private static RecordType Type() => ModelRecords.Parse("supply", "po-authority-rule", Flat());

    private static Dictionary<string, object?> Row(string? currency = "IRR", string? role = "PRC.Manager", decimal min = 0, decimal? max = 1000, bool active = true)
        => new() { ["level"] = 1, ["currency"] = currency, ["approver-role"] = role, ["min-amount"] = min, ["max-amount"] = max, ["is-active"] = active };

    /// <summary>The message (en) of the first rule the row breaks, with the answers the engine would read: the role exists, it may approve, and the number of clashing active rows.</summary>
    private static string? Broken(Dictionary<string, object?> row, bool known = true, bool approver = true, int clash = 0)
    {
        var rules = Type().Rules!;
        var holds = rules.Where(r => r.Holds.Count > 0).ToDictionary(r => r, r => (IReadOnlyDictionary<string, object?>)r.Holds.ToDictionary(h => h.Name, h => (object?)(h.Permission is null ? known : known && approver)));
        var counts = rules.Where(r => r.Counts.Count > 0).ToDictionary(r => r, r => (IReadOnlyDictionary<string, object?>)r.Counts.ToDictionary(c => c.Name, c => (object?)(double)clash));
        var broken = RecordRules.Broken(rules, row, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), counts, DateTime.Today, null, null, holds);
        return broken is null ? null : RecordRules.MessageOf(broken).Texts["en"];
    }

    [Fact]
    public void The_rules_of_the_model_refuse_what_the_old_save_refused_in_its_order()
    {
        Assert.Null(Broken(Row()));
        Assert.Null(Broken(Row(max: null)));
        Assert.StartsWith("Enter the currency", Broken(Row(currency: ""), known: false));                      // Po_Err_RuleIncomplete, before every other check
        Assert.StartsWith("Enter the currency", Broken(Row(role: null)));
        Assert.StartsWith("The amounts are invalid", Broken(Row(min: 500, max: 100), known: false));            // Po_Err_RuleRange
        Assert.StartsWith("The amounts are invalid", Broken(Row(min: -1)));
        Assert.StartsWith("The approver role does not exist", Broken(Row(active: false), known: false));       // Po_Err_RuleRole, active or not
        Assert.StartsWith("This role has no purchase order approve", Broken(Row(), approver: false));          // Po_Err_RuleRoleNoApprove
        Assert.Null(Broken(Row(active: false), approver: false));                                               // an inactive rule routes nothing: an old rule can still be switched off
        Assert.StartsWith("The amount range overlaps", Broken(Row(), clash: 1));                                // Po_Err_RuleOverlap
        Assert.Null(Broken(Row(active: false), clash: 1));
    }

    [Fact]
    public async Task The_clash_count_compares_the_ranges_of_the_active_rows_of_the_currency_with_the_saved_row()
    {
        var type = Type();
        // the columns the start resolves from the entity (ModelAdoptions), set by hand as there is no database here
        ModelAdoptions.Set(type.Key, new AdoptedTable("[dbo].[PurchaseOrderAuthorityRules]", new Dictionary<string, string>
        {
            ["id"] = "[PurchaseOrderAuthorityRuleId]", ["level"] = "[Level]", ["min-amount"] = "[MinAmount]", ["max-amount"] = "[MaxAmount]", ["currency"] = "[Currency]",
            ["approver-role"] = "[ApproverRole]", ["description"] = "[Description]", ["is-active"] = "[IsActive]",
        }));
        var count = type.Rules!.Single(r => r.Counts.Count == 1).Counts[0];
        Assert.Equal((Model, "currency"), (count.RecordType, count.Match!["currency"]!.GetValue<string>()));

        async Task<(string Sql, List<object?> Parameters)> SqlAsync(Dictionary<string, object?> row)
        {
            var parameters = new List<object?>();
            var filter = new RecordFilter(type, parameters);
            filter.Fixed(await RecordWhere.PrepareAsync(null!, filter, type, count.Where, name => row.GetValueOrDefault(name) is { } v ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null, default), null);
            return (filter.Sql, parameters);
        }

        // other.min <= saved.max and (other.max >= saved.min or other.max is open), among the active rows
        var (closed, values) = await SqlAsync(Row(min: 500, max: 600));
        Assert.Contains("[MinAmount] <= ", closed, StringComparison.Ordinal);
        Assert.Contains("[MaxAmount] >= ", closed, StringComparison.Ordinal);
        Assert.Contains("[MaxAmount] IS NULL", closed, StringComparison.Ordinal);
        Assert.Contains(" OR ", closed, StringComparison.Ordinal);
        Assert.Contains("[IsActive]", closed, StringComparison.Ordinal);
        Assert.Contains(600m, values.Select(v => Convert.ToDecimal(v, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Contains(500m, values.Select(v => Convert.ToDecimal(v, System.Globalization.CultureInfo.InvariantCulture)));

        // a saved row with no upper limit reaches every higher row: the optional parameter drops only its own condition
        var (open, _) = await SqlAsync(Row(min: 500, max: null));
        Assert.DoesNotContain("[MinAmount] <= ", open, StringComparison.Ordinal);
        Assert.Contains("[MaxAmount] >= ", open, StringComparison.Ordinal);
    }

    private static (IServiceProvider Services, FakePermissionService Permissions, string Db) World()
    {
        var name = "po-rule-" + Guid.NewGuid();
        using (var db = PemsDbContextFactory.CreateInMemory(name))
        {
            db.Roles.Add(new ApplicationRole("PRC.Manager") { NormalizedName = "PRC.MANAGER" });
            db.Roles.Add(new ApplicationRole("DIR") { NormalizedName = "DIR" });
            db.SaveChanges();
        }
        var permissions = new FakePermissionService();
        var services = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(name)).AddSingleton<IPermissionService>(permissions).BuildServiceProvider();
        return (services, permissions, name);
    }

    [Fact]
    public async Task Holds_answers_whether_the_role_a_field_names_exists_and_holds_the_permission()
    {
        var (services, permissions, name) = World();
        permissions.DeniedForRole.Add(("DIR", "PurchaseOrder", "Approve"));
        IReadOnlyList<RecordRuleHold> holds = [new("known", "approver-role", null), new("approver", "approver-role", "PurchaseOrder.Approve")];
        await using var db = PemsDbContextFactory.CreateInMemory(name);

        async Task<(bool Known, bool Approver)> ReadAsync(string? role)
        {
            var answers = await RecordRuleHolds.ReadAsync(services, db, holds, new Dictionary<string, object?> { ["approver-role"] = role }, default);
            return ((bool)answers["known"]!, (bool)answers["approver"]!);
        }

        Assert.Equal((true, true), await ReadAsync("PRC.Manager"));
        Assert.Equal((true, true), await ReadAsync(" PRC.Manager "));
        Assert.Equal((true, false), await ReadAsync("DIR"));              // the role lost the permission
        Assert.Equal((false, false), await ReadAsync("NoSuchRole"));
        Assert.Equal((false, false), await ReadAsync(null));
    }

    [Fact]
    public void Holds_is_checked_as_a_rule_declares_it()
    {
        var type = Type();
        List<DefinitionFieldError> Check(string rules) { var errors = new List<DefinitionFieldError>(); RecordRules.Validate(JsonNode.Parse(rules), type, errors); return errors; }

        Assert.Empty(Check("""[{ "when": "not holds.a", "message": { "en": "x", "fa": "x" }, "holds": { "a": { "role": "approver-role", "permission": "PurchaseOrder.Approve" } } }]"""));
        Assert.Contains(Check("""[{ "when": "not holds.a", "message": { "en": "x", "fa": "x" } }]"""), e => e.Pointer == "/rules/0/holds" && e.Code == "required");
        Assert.Contains(Check("""[{ "when": "not holds.a", "message": { "en": "x", "fa": "x" }, "holds": { "a": { "role": "level" } } }]"""), e => e.Pointer == "/rules/0/holds/a/role");
        Assert.Contains(Check("""[{ "when": "not holds.a", "message": { "en": "x", "fa": "x" }, "holds": { "a": { "role": "approver-role", "permission": "Approve" } } }]"""), e => e.Pointer == "/rules/0/holds/a/permission");
        Assert.Contains(Check("""[{ "when": "not holds.a", "message": { "en": "x", "fa": "x" }, "holds": { "a": { "role": "approver-role", "colour": 1 } } }]"""), e => e.Code == "unknown-property");
    }

    [Fact]
    public async Task The_approver_choices_are_the_roles_that_hold_the_approve_permission()
    {
        var (services, permissions, _) = World();
        permissions.DeniedForRole.Add(("DIR", "PurchaseOrder", "Approve"));
        var provider = new RoleOptionsProvider(services.GetRequiredService<IServiceScopeFactory>());
        var source = (JsonObject)ShippedDefinitions.Load("data-source", "po-authority-approver-role-options")["payload"]!;
        Assert.Equal(provider.Key, source["provider"]!.GetValue<string>());
        var parameters = ((JsonObject)source["parameters"]!).ToDictionary(p => p.Key, p => (string?)p.Value!.GetValue<string>());
        Assert.Empty(provider.ValidateParameters((JsonObject)source["parameters"]!));
        Assert.NotEmpty(provider.ValidateParameters(new JsonObject { ["permission"] = "Approve" }));

        Assert.Equal(new[] { "PRC.Manager" }, (await provider.LoadAsync(new DataSourceRequest("en", ["SystemAdmin"], "hamid", parameters), default)).Select(o => o.Value));
        Assert.Equal(new[] { "DIR", "PRC.Manager" }, (await provider.LoadAsync(new DataSourceRequest("en", ["SystemAdmin"], "hamid", new Dictionary<string, string?>()), default)).Select(o => o.Value));
    }

    [Fact]
    public void The_page_writes_through_the_record_engine_and_only_the_administrator_reaches_the_rows()
    {
        JsonObject Action(string key) => (JsonObject)ShippedDefinitions.Load("action", key)["payload"]!;
        foreach (var (key, handler) in new[] { ("po-authority-create", "record.create"), ("po-authority-edit", "record.update"), ("po-authority-toggle", "record.toggle") })
        {
            Assert.Equal(handler, Action(key)["handler"]!.GetValue<string>());
            Assert.Equal(Model, Action(key)["parameters"]!["recordType"]!.GetValue<string>());
        }
        // an unticked "active" on a new rule is an inactive rule, as the old save read it
        Assert.Equal("false", Action("po-authority-create")["parameters"]!["defaults"]!["is-active"]!.GetValue<string>());

        var type = Type();
        Assert.Equal(new[] { "trim", "upper" }, Flat()["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "currency")!["normalize"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.NotNull(type.Adopt);
        var text = ShippedDefinitions.Text("model", Model);
        Assert.DoesNotContain("operation.invoke", text, StringComparison.Ordinal);
        Assert.DoesNotContain("operation-options", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"entity\"", text, StringComparison.Ordinal);
        Assert.Equal("none", Flat()["rowAccess"]!["default"]!.GetValue<string>());
        Assert.Equal(new[] { "SystemAdmin" }, Flat()["rowAccess"]!["rules"]![0]!["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
    }
}
