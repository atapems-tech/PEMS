using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Numbering;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Services;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1118: the technical queries are the model documents.technical-query and its flow documents.technical-query-response; no service or named query is left. The rows and the rights are those of the
/// old code: every signed-in user reads the lists and raises a query, only the responsible discipline answers, and the answer goes to the discipline of the person who raised it.
/// </summary>
public sealed class TechnicalQueryShippedTests
{
    private const string Raiser = "raiser", Responsible = "responsible", Other = "other", NoEmployee = "guest";

    private static async Task<PEMSDbContext> DbAsync()
    {
        var db = PemsDbContextFactory.CreateInMemory("tq-" + Guid.NewGuid());
        db.Projects.Add(new Project { ProjectId = 5, ProjectName = "JPC", ProjectCode = "JPC", IsActive = true });
        foreach (var (id, user) in new[] { (1, Raiser), (2, Responsible), (3, Other) })
        {
            db.Disciplines.Add(new Discipline { DisciplineId = id, Name = "Discipline " + id, Code = "D" + id, IsActive = true });
            db.Employees.Add(new Employee { EmployeeId = 10 + id, FirstName = "E", LastName = "E" + id, DisciplineId = id, IsActive = true });
            db.Users.Add(new ApplicationUser { UserName = user, NormalizedUserName = user.ToUpperInvariant(), EmployeeId = 10 + id });
        }
        db.Users.Add(new ApplicationUser { UserName = NoEmployee, NormalizedUserName = NoEmployee.ToUpperInvariant() });
        await db.SaveChangesAsync();
        await ShippedFlows.ShipAsync(new ServiceCollection().AddSingleton(db).BuildServiceProvider(), ShippedFlows.TechnicalQuery);
        return db;
    }

    private static Task<ActionOutcome> Run(PEMSDbContext db, string user, string action, params (string Name, object? Value)[] values)
        => ShippedSteps.RunAsync(db, new WorkflowRuntimeService(db, actionRegistry: PemsWorkflowContracts.CreateActionRegistry()), ShippedDefinitions.Payload("action", action), user, ["Engineer"], values);

    private static async Task<TechnicalQuery> RaisedAsync(PEMSDbContext db, string user = Raiser)
    {
        var outcome = await Run(db, user, "tq-raise", ("queryType", " tq "), ("subject", "Nozzle size"), ("projectId", 5), ("disciplineId", 2), ("priority", "High"));
        Assert.True(outcome.Ok, outcome.FormError?.ToString());
        return await db.TechnicalQueries.AsNoTracking().OrderBy(q => q.TechnicalQueryId).LastAsync();
    }

    private static async Task<string?> WaitsForAsync(PEMSDbContext db)
        => (await db.WorkflowInstanceStages.AsNoTracking().SingleAsync(s => s.Status == "Pending")).AssignedToRole;

    [Fact]
    public async Task A_raised_query_is_open_and_waits_for_the_responsible_discipline()
    {
        await using var db = await DbAsync();
        var query = await RaisedAsync(db);

        Assert.Equal(("TQ", "Nozzle size", 5, 2, "High", "Open", (int?)11, true), (query.QueryType, query.Subject, query.ProjectId, query.DisciplineId, query.Priority, query.Status, query.RaisedById, query.IsActive));
        Assert.Equal("Discipline:2", await WaitsForAsync(db));
    }

    [Theory]
    [InlineData("XX", "Nozzle size")]
    [InlineData("TQ", "  ")]
    public async Task A_wrong_type_or_an_empty_subject_is_refused_and_nothing_is_written(string type, string subject)
    {
        await using var db = await DbAsync();
        Assert.False((await Run(db, Raiser, "tq-raise", ("queryType", type), ("subject", subject), ("projectId", 5), ("disciplineId", 2), ("priority", "Low"))).Ok);
        Assert.Empty(await db.TechnicalQueries.AsNoTracking().ToListAsync());
    }

    [Theory]
    [InlineData(Raiser)]
    [InlineData(Other)]
    [InlineData(NoEmployee)]
    public async Task Only_the_responsible_discipline_answers(string user)
    {
        await using var db = await DbAsync();
        var query = await RaisedAsync(db);

        Assert.False((await Run(db, user, "technical-query-respond", ("technicalQueryId", query.TechnicalQueryId), ("responseText", "DN 50"))).Ok);
        Assert.Equal(("Open", (string?)null), await db.TechnicalQueries.AsNoTracking().Select(q => new ValueTuple<string, string?>(q.Status, q.ResponseText)).SingleAsync());
    }

    [Fact]
    public async Task The_answer_is_kept_and_goes_to_the_discipline_of_the_raiser()
    {
        await using var db = await DbAsync();
        var id = (await RaisedAsync(db)).TechnicalQueryId;

        Assert.False((await Run(db, Responsible, "technical-query-respond", ("technicalQueryId", id), ("responseText", " "))).Ok);
        var outcome = await Run(db, Responsible, "technical-query-respond", ("technicalQueryId", id), ("responseText", "DN 50"));
        Assert.True(outcome.Ok, outcome.FormError?.ToString());

        var query = await db.TechnicalQueries.AsNoTracking().SingleAsync();
        Assert.Equal(("PendingConfirmation", "DN 50", (int?)12), (query.Status, query.ResponseText, query.RespondedById));
        Assert.NotNull(query.RespondedDate);
        Assert.Equal("Discipline:1", await WaitsForAsync(db));
    }

    /// <summary>Confirm and reopen ask for the plain roles of the user, as the old service did: nobody gains the right by the conversion.</summary>
    [Theory]
    [InlineData("technical-query-confirm")]
    [InlineData("technical-query-reopen")]
    public async Task Confirm_and_reopen_keep_the_plain_roles_of_the_user(string action)
    {
        await using var db = await DbAsync();
        var id = (await RaisedAsync(db)).TechnicalQueryId;
        Assert.True((await Run(db, Responsible, "technical-query-respond", ("technicalQueryId", id), ("responseText", "DN 50"))).Ok);

        Assert.False((await Run(db, Raiser, action, ("technicalQueryId", id), ("reason", "Not clear"))).Ok);
        Assert.Equal("PendingConfirmation", (await db.TechnicalQueries.AsNoTracking().SingleAsync()).Status);
        var step = ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]![0]!;
        Assert.Null(step["parameters"]![WorkflowExecuteAction.ActAs]);
    }

    [Fact]
    public async Task The_list_holds_the_active_queries_under_its_filters_newest_first()
    {
        await using var db = await DbAsync();
        TechnicalQuery Row(int id, string type, string status, int project, int days, bool active = true) => new()
        {
            TechnicalQueryId = id, QueryNumber = "N" + id, QueryType = type, Status = status, ProjectId = project, DisciplineId = 2, Subject = "S", IsActive = active,
            RaisedDate = new DateTime(2026, 12, id), RequiredResponseDate = DateTime.Now.AddDays(days)
        };
        db.TechnicalQueries.AddRange(Row(1, "TQ", "Open", 5, -1), Row(2, "RFI", "Closed", 5, -1), Row(3, "TQ", "Reopened", 6, 4), Row(4, "TQ", "Open", 5, 1, active: false));
        await db.SaveChangesAsync();

        List<Dictionary<string, object?>> Read(string source, params (string, string?)[] given) => InMemoryRecordSteps.Rows(db, source, given.ToDictionary(g => g.Item1, g => g.Item2));
        Assert.Equal([1, 2, 3], Read("tq-list").Select(r => (int)r["technicalQueryId"]!).Order());
        Assert.Equal(["N1"], Read("tq-list", ("queryType", "TQ"), ("projectId", "5")).Select(r => (string?)r["queryNumber"]));
        Assert.Equal([1], Read("tq-list").Where(r => r["isOverdue"] is true).Select(r => (int)r["technicalQueryId"]!));   // a closed one is not late

        // the details show any query, also a switched-off one, as before
        var head = Assert.Single(InMemoryRecordSteps.Rows(db, "tq-head", new Dictionary<string, string?> { ["id"] = "4" },
            new() { ["tq-workflow"] = [ShippedRows.Row(("recordId", 4), ("stage", "PendingResponse"), ("status", "Completed"))] }));
        Assert.Equal(("N4", "JPC", "Discipline 2", ""), (head["queryNumber"], head["project"], head["discipline"], head["workflowStage"]));
    }

    [Fact]
    public void The_model_gives_the_number_the_open_rights_and_no_address_of_its_own()
    {
        var model = ShippedDefinitions.ContainerPayload("model", "documents.technical-query");
        var number = (string?)model["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "query-number")!["numbering"];
        Assert.Equal("{field:query-type}-{field:project}-{counter:TechnicalQuery:{field:query-type}:{field:project}:4}", number);
        Assert.NotNull(NumberTokens.Parse(number, out _));

        Assert.Equal(["create", "edit", "read"], model["access"]!["everyone"]!.AsArray().Select(r => (string?)r).Order());   // as before: no permission was asked
        Assert.Equal(["create", "delete", "edit", "export", "read", "toggle", "transition"], model["access"]!["derivedOff"]!.AsArray().Select(r => (string?)r).Order());
        Assert.Equal("-raised-date", (string?)ShippedDefinitions.Payload("data-source", "tq-list")["parameters"]!["sort"]![0]);
        Assert.Equal("record.attach", (string?)ShippedDefinitions.Payload("action", "tq-upload-attachment")["handler"]);
    }
}
