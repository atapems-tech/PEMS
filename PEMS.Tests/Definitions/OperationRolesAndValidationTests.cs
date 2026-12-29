using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

public interface IRolesTestService
{
    [PemsOperation("RolesTest", "Admin", Roles = "SystemAdmin, Auditor")]
    Task<bool> AdminAsync(int id);

    [PemsOperation("RolesTest", "Open")]
    Task<bool> OpenAsync(int id);


    [PemsOperation("RolesTest", "Tell")]
    Task<OperationAnswer> TellAsync(int id);
}

public sealed class RolesTestService : IRolesTestService
{
    public static string? Last;
    public Task<bool> AdminAsync(int id) { Last = "admin " + id; return Task.FromResult(true); }
    public Task<bool> OpenAsync(int id) { Last = "open " + id; return Task.FromResult(true); }
    public Task<OperationAnswer> TellAsync(int id) => Task.FromResult(id switch { 1 => new OperationAnswer(true, "Done: form a.", "انجام شد: فرم a."), 2 => new OperationAnswer(false, "Not now.", "اکنون نه."), 3 => (false, "One text."), _ => (true, null) });
}

/// <summary>SCRUM-773 (an operation names the roles that may run it).</summary>
public sealed class OperationRolesAndValidationTests
{
    private static readonly OperationCatalog Operations = OperationCatalog.Scan(typeof(OperationRolesAndValidationTests).Assembly);

    private sealed class Access : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static (IServiceScopeFactory Scopes, string Db) Setup()
    {
        var db = "ops-" + Guid.NewGuid();
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access())
            .AddScoped<IRolesTestService, RolesTestService>().AddSingleton(Operations).BuildServiceProvider();
        return (sp.GetRequiredService<IServiceScopeFactory>(), db);
    }

    private static string En(PEMS.UI.Abstractions.TranslatableText t) => t.Resolve(new CultureInfo("en"));

    private static ActionInvocation Run(string action, string[] roles, JsonObject? parameters = null, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", roles, "hamid", parameters ?? new JsonObject { ["service"] = "RolesTest", ["action"] = action, ["args"] = new JsonObject { ["id"] = "field:id" } });

    [Theory]
    [InlineData("SystemAdmin", true)]
    [InlineData("auditor", true)]                       // roles are compared without case
    [InlineData("Planner", false)]
    public async Task An_operation_with_roles_runs_only_for_a_caller_who_holds_one_of_them(string role, bool allowed)
    {
        var (scopes, _) = Setup();
        var outcome = await new OperationInvokeAction(scopes, Operations).ExecuteAsync(Run("Admin", [role], null, ("id", "5")), CancellationToken.None);
        Assert.Equal(allowed, outcome.Ok);
        if (!allowed) Assert.Equal("You may not do this.", En(outcome.FormError!));
    }

    [Fact]
    public async Task An_operation_without_roles_still_runs_for_any_role_and_the_roles_are_described_for_the_designers()
    {
        var (scopes, _) = Setup();
        Assert.True((await new OperationInvokeAction(scopes, Operations).ExecuteAsync(Run("Open", ["Planner"], null, ("id", "1")), CancellationToken.None)).Ok);
        var described = Operations.Describe().Single(o => o.Model == "RolesTest" && o.Action == "Admin");
        Assert.Equal(["SystemAdmin", "Auditor"], described.Roles);
        Assert.Empty(Operations.Describe().Single(o => o.Model == "RolesTest" && o.Action == "Open").Roles!);
    }

    [Theory]
    [InlineData("1", true, "Done: form a.", "انجام شد: فرم a.")]
    [InlineData("2", false, "Not now.", "اکنون نه.")]
    [InlineData("3", false, "One text.", "One text.")]
    [InlineData("4", true, null, null)]                  // the action's own success text is shown
    public async Task An_answer_in_two_languages_is_shown_in_the_one_of_the_user(string id, bool ok, string? en, string? fa)   // SCRUM-767
    {
        var (scopes, _) = Setup();
        var outcome = await new OperationInvokeAction(scopes, Operations).ExecuteAsync(Run("Tell", ["Planner"], null, ("id", id)), CancellationToken.None);
        Assert.Equal(ok, outcome.Ok);
        var text = ok ? outcome.Message : outcome.FormError;
        Assert.Equal((en, fa), (text?.Resolve(new CultureInfo("en")), text?.Resolve(new CultureInfo("fa"))));
    }
}
