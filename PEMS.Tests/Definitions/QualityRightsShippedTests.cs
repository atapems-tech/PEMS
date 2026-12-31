using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1367: quality control asks the Inspection rights. The definitions name them and the engine answers for the default grants of each role: who reads, who records, who approves and closes.
/// The quality manager closes by role, without the approve right. No database.
/// </summary>
public sealed class QualityRightsShippedTests
{
    private const string View = "Inspection.View", Create = "Inspection.Create", Approve = "Inspection.Approve", Contracts = "Contracts.View";

    private sealed class Grants(Dictionary<string, string[]> held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || permission.Split('|').Any(p => roles.Any(r => held.GetValueOrDefault(r)?.Contains(p) == true)));
    }

    private static readonly Grants Access = new(new()
    {
        ["Viewer"] = [View],
        ["MaintenanceEngineer"] = [View, Create],
        ["QAManager"] = [View, Create],
        ["EngineeringManager"] = [View, Create, Approve],
        ["ContractReader"] = [Contracts],
    });

    private static readonly IServiceProvider Services = new ServiceCollection().AddSingleton<IDefinitionAccess>(Access).BuildServiceProvider();

    private static readonly string[] Models = ["itp", "itp-line", "ncr"];
    private static readonly string[] Screens = ["quality.qc"];

    private static RecordModel Type(string slug)
    {
        var type = ModelRecords.Parse("quality", slug, ShippedDefinitions.Payload("model", "quality." + slug).ToJsonString());
        using var db = PemsDbContextFactory.CreateInMemory("quality-rights-" + Guid.NewGuid());
        Assert.Empty(ModelAdoptions.Register(type, db.Model));   // the columns of the adopted table, as at start
        return type;
    }

    private static IEnumerable<(string Key, string? Right)> Rights(string section) => Models.Select(m => ShippedDefinitions.Members("model", "quality." + m))
        .Concat(Screens.Select(s => ShippedDefinitions.ContainerPayload("screen", s)))
        .SelectMany(p => p[section] as JsonObject ?? []).Where(d => d.Key != "contract-itps")   // the page of a contract shows it, under the right of contracts
        .Select(d => (d.Key, d.Value!["payload"]!["permission"]?.GetValue<string>()));

    private static async Task<string[]> OpenAsync(string section, string role)
    {
        var open = new List<string>();
        foreach (var (key, right) in Rights(section))
            if (await Access.CanOpenAsync(right, [role])) open.Add(key);
        return open.Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Whether the server lets the role take the step: the roles of the step, then its gate (a row condition of the gate is returned as SQL).</summary>
    private static async Task<string> StepAsync(string flow, string step, string role)
    {
        var type = Type(flow);
        var transition = ModelFlow.Parse("quality." + flow, ShippedDefinitions.Payload("flow", "quality." + flow).ToJsonString())!.Transitions.Single(t => t.Slug == step);
        if (await ModelFlows.RefusalAsync(Services, type, transition, [role], default) is not null) return "1 = 0";
        return transition.Gate is { } gate ? RecordGates.Sql(await RecordRowAccess.BindAsync(Services, type, [role], default), gate, "sara", _ => "@p") : "1 = 1";
    }

    /// <summary>Whether any branch of the condition is left when the closed ones (<c>1 = 0</c>) are taken out.</summary>
    private static async Task<bool> MayAsync(string flow, string step, string role)
        => (await StepAsync(flow, step, role)).Replace("1 = 0", "").Replace(" OR ", "").Trim('(', ')', ' ').Length > 0;

    [Fact]
    public async Task A_user_without_the_right_gets_no_page_no_rows_no_form_and_no_action()
    {
        foreach (var section in new[] { "pages", "forms", "actions" }) Assert.Empty(await OpenAsync(section, "Nobody"));
        Assert.Empty(await OpenAsync("sources", "Nobody"));
        Assert.Equal(6, Rights("pages").Count());
    }

    [Fact]
    public async Task A_viewer_reads_everything_and_writes_nothing()
    {
        Assert.Equal(Rights("pages").Count(), (await OpenAsync("pages", "Viewer")).Length);
        // the list of the equipment page asks the right of the equipment, the choices and the values of three forms the right of their form
        Assert.Equal(["equipment-ncrs", "qc-itp-line-options", "qc-itp-options", "qc-ncr-for-disposition"], Rights("sources").Select(s => s.Key).Except(await OpenAsync("sources", "Viewer")).Order(StringComparer.Ordinal));
        foreach (var section in new[] { "forms", "actions" }) Assert.Empty(await OpenAsync(section, "Viewer"));
    }

    [Theory]
    [InlineData("QAManager")]
    [InlineData("MaintenanceEngineer")]
    public async Task Who_holds_create_opens_the_forms_and_records(string role)
    {
        foreach (var section in new[] { "forms", "actions" }) Assert.Equal(Rights(section).Count(), (await OpenAsync(section, role)).Length);
        foreach (var step in new[] { "notify", "pass", "fail" }) Assert.True(await MayAsync("itp-line", step, role), step);
        Assert.False(await MayAsync("itp-line", "pass", "Viewer"));
    }

    [Theory]
    [InlineData("QAManager", true)]
    [InlineData("EngineeringManager", true)]
    [InlineData("MaintenanceEngineer", false)]
    [InlineData("Viewer", false)]
    [InlineData("Nobody", false)]
    public async Task An_itp_is_approved_and_an_ncr_closed_with_the_approve_right_or_by_the_quality_manager(string role, bool may)
    {
        Assert.Equal(may, await MayAsync("itp", "approve", role));
        Assert.Equal(may, await MayAsync("ncr", "close", role));
    }

    [Theory]
    [InlineData("QAManager", true)]
    [InlineData("EngineeringManager", false)]
    [InlineData("MaintenanceEngineer", false)]
    public async Task A_critical_ncr_is_decided_by_the_quality_manager_only(string role, bool may)
    {
        Assert.Equal(may, await MayAsync("ncr", "approve", role));
        Assert.Equal(may, await MayAsync("ncr", "reject", role));
    }

    [Fact]
    public async Task A_closed_ncr_is_reopened_only_by_who_may_close_it()
    {
        foreach (var step in new[] { "disposition", "disposition-critical" })
        {
            Assert.Contains("NOT IN", await StepAsync("ncr", step, "MaintenanceEngineer"));    // every status but closed
            Assert.DoesNotContain("1 = 1", await StepAsync("ncr", step, "MaintenanceEngineer"));
            Assert.Contains("1 = 1", await StepAsync("ncr", step, "QAManager"));               // any status
            Assert.False(await MayAsync("ncr", step, "Viewer"));
        }
    }

    [Fact]
    public async Task The_lists_of_other_modules_keep_their_own_readers()
    {
        var source = ShippedDefinitions.Payload("data-source", "contract-itps");
        Assert.Equal(Contracts, source["permission"]!.GetValue<string>());
        Assert.Equal("quality.itp", source["parameters"]!["model"]!.GetValue<string>());
        foreach (var model in Models)
        {
            var read = await RecordAccess.ReaderAsync(Services, Type(model), null, ["ContractReader"], default);
            Assert.Null(RecordRowAccess.Condition(read!, ["ContractReader"], "sara", _ => "@p"));   // every row: the right stands on the source, not on the model
        }
    }

    [Fact]
    public void The_gates_are_valid_and_refuse_in_both_languages()
    {
        foreach (var model in Models)
        {
            var gates = ShippedDefinitions.ContainerPayload("model", "quality." + model)["access"]!["gates"]!.AsObject();
            var errors = new List<DefinitionFieldError>();
            RecordGates.Validate(gates, null, Type(model), errors);
            Assert.Empty(errors);
            foreach (var step in ShippedDefinitions.Payload("flow", "quality." + model)["transitions"]!.AsArray().Where(t => t!["gate"] is not null))
            {
                var message = gates[step!["gate"]!.GetValue<string>()]!["message"]!;
                Assert.False(string.IsNullOrWhiteSpace(message["fa"]?.GetValue<string>()) || string.IsNullOrWhiteSpace(message["en"]?.GetValue<string>()));
            }
        }
    }
}
