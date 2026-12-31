using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1082: the lists of the letter page (recipients, referrals, attachments, approval steps, reviews, tags): whose rows a reader sees and what each row shows.</summary>
public sealed class LetterListsShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0);

    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);

    private static RecordModel Type(string slug) => ModelRecords.Parse("correspondence", slug, ShippedDefinitions.Payload("model", "correspondence." + slug));

    private static Dictionary<string, object?> Row(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    private static ExpressionContext Context(Dictionary<string, object?> row, int? userId = 1, params string[] roles)
        => new(new Dictionary<string, object?> { ["row"] = RecordRules.Shown(row), ["user"] = new Dictionary<string, object?> { ["id"] = userId, ["roles"] = roles } }, Now);

    private static CompiledExpression Computed(string source, string name)
        => ExpressionCompiler.Compile(Source(source)["parameters"]!["computed"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == name)!["expression"]!.GetValue<string>(), ["row", "user"]);

    [Theory]
    [InlineData("letter-recipients")]
    [InlineData("letter-referrals")]
    [InlineData("letter-attachments")]
    [InlineData("letter-steps")]
    [InlineData("letter-reviews")]
    [InlineData("letter-tags")]
    public void A_list_shows_the_rows_of_one_letter_that_the_reader_may_see(string key)
    {
        var source = Source(key);
        Assert.Equal("record", (string?)source["provider"]);
        Assert.Equal("Correspondence.View", (string?)source["permission"]);
        Assert.Equal("param:id", (string?)source["parameters"]!["where"]!["letter"]);
        var type = Type(((string)source["parameters"]!["model"]!)["correspondence.".Length..]);
        Assert.All(type.RowAccess!, rule => Assert.Equal("letter", rule.From));   // who may not see the letter sees none of its rows
    }

    [Fact]
    public void A_blind_copy_is_listed_for_the_author_the_approvers_and_that_recipient_only()
    {
        var rules = ShippedDefinitions.Payload("model", "correspondence.letter-recipient")["rowAccess"]!["rules"]!.AsArray().Select(r => r!.AsObject()).ToList();
        var everyone = rules.Where(r => r["everyone"] is not null).Select(r => r["where"]!.ToJsonString()).ToList();
        Assert.Equal(["""{"type":{"notIn":["Bcc"]}}""", """{"letter.registered-by":"$userId"}""", """{"employee":"$userEmployee"}"""], everyone);
        Assert.Contains(rules, r => (string?)r["permission"] == "Correspondence.Approve" && r["where"] is null);
        Assert.Contains(rules, r => r["roles"]?.ToJsonString() == """["SystemAdmin"]""" && r["where"] is null);
    }

    [Theory]
    [InlineData("Approved", "PendingApproval", 1, 2, "done")]
    [InlineData("Rejected", "Rejected", 1, null, "rejected")]
    [InlineData("Pending", "PendingApproval", 2, 2, "current")]
    [InlineData("Pending", "PendingApproval", 3, 2, "upcoming")]
    [InlineData("Pending", "ReturnedForRevision", 2, 2, "upcoming")]
    public void The_first_open_step_of_a_letter_in_approval_is_the_current_one(string status, string letterStatus, int order, int? firstPending, string expected)
    {
        var row = Row(("status", status), ("letterStatus", letterStatus), ("step-order", order), ("firstPending", firstPending));
        Assert.Equal(expected, Computed("letter-steps", "stepState").Evaluate(Context(row)));
    }

    [Theory]
    [InlineData("SystemAdmin", "PendingApproval", "Pending", true)]
    [InlineData("SystemAdmin", "PendingApproval", "Approved", false)]
    [InlineData("SystemAdmin", "Approved", "Pending", false)]
    [InlineData("Viewer", "PendingApproval", "Pending", false)]
    public void Only_the_administrator_gives_an_open_step_to_another_approver(string role, string letterStatus, string status, bool expected)
        => Assert.Equal(expected, Computed("letter-steps", "canReassign").EvaluateCondition(Context(Row(("status", status), ("letterStatus", letterStatus)), 1, role)));

    [Theory]
    [InlineData(1, "Draft", true)]
    [InlineData(1, "ReturnedForRevision", true)]
    [InlineData(1, "Sent", false)]
    [InlineData(2, "Draft", false)]
    [InlineData(2, "ReturnedForRevision", false)]
    public void The_author_of_a_letter_being_written_removes_its_files(int user, string status, bool expected)
        => Assert.Equal(expected, Computed("letter-attachments", "canRemove").EvaluateCondition(Context(Row(("author", 1), ("letterStatus", status)), user)));

    [Fact]
    public void A_referral_is_overdue_until_it_is_completed()
    {
        Assert.True(Computed("letter-referrals", "overdue").EvaluateCondition(Context(Row(("status", "Pending"), ("due-date", Now.AddDays(-1))))));
        Assert.False(Computed("letter-referrals", "overdue").EvaluateCondition(Context(Row(("status", "Pending"), ("due-date", Now.Date)))));   // due today is not late yet
        Assert.False(Computed("letter-referrals", "overdue").EvaluateCondition(Context(Row(("status", "Completed"), ("due-date", Now.AddDays(-9))))));
        Assert.False(Computed("letter-referrals", "overdue").EvaluateCondition(Context(Row(("status", "Pending"), ("due-date", null)))));
    }

    [Theory]
    [InlineData("Sara Ahmadi", "Finance", "Acme", "Sara Ahmadi")]
    [InlineData(null, "Finance", "Acme", "Finance")]
    [InlineData(null, null, "Acme", "Acme")]
    [InlineData(null, null, null, "-")]
    public void A_recipient_is_an_employee_a_department_or_an_outside_name(string? employee, string? department, string? outside, string expected)
        => Assert.Equal(expected, Computed("letter-recipients", "name").Evaluate(Context(Row(("employeeName", employee), ("departmentName", department), ("external-name", outside)))));

    [Fact]
    public void The_choices_for_another_approver_are_the_holders_of_the_right_first_then_the_staff()
    {
        var parameters = Source("letter-approvers-opts")["parameters"]!.AsObject();
        Assert.Equal("Correspondence.Approve", (string?)parameters["firstWithPermission"]);
        var users = new UserOptionsProvider(null!);
        Assert.Empty(users.ValidateParameters(parameters));
        Assert.Contains(users.ValidateParameters((JsonObject)JsonNode.Parse("""{ "firstWithPermission": "Approve" }""")!), e => e.Pointer == "/firstWithPermission");
        Assert.Contains(users.ValidateParameters((JsonObject)JsonNode.Parse("""{ "readers": [] }""")!), e => e.Pointer == "/readers");
        // only an administrator chooses another approver, so nobody else is given the names
        var readers = parameters["readers"]!.ToJsonString();
        Assert.True(UserOptionsProvider.MayRead(readers, ["SystemAdmin"]));
        Assert.False(UserOptionsProvider.MayRead(readers, ["Engineer"]));
        Assert.True(UserOptionsProvider.MayRead(null, ["Engineer"]));
    }

    [Fact]
    public async Task A_holder_of_the_right_is_offered_first_also_without_an_active_employee()
    {
        var name = nameof(A_holder_of_the_right_is_offered_first_also_without_an_active_employee);
        using (var db = PemsDbContextFactory.CreateInMemory(name))
        {
            db.Employees.Add(new Employee { EmployeeId = 11, FirstName = "A", LastName = "Staff", IsActive = true });
            db.Users.AddRange(
                new ApplicationUser { Id = 1, UserName = "staff", FullName = "A Staff", EmployeeId = 11, IsActive = true },
                new ApplicationUser { Id = 2, UserName = "boss", FullName = "Z Boss", IsActive = true },
                new ApplicationUser { Id = 3, UserName = "guest", FullName = "B Guest", IsActive = true },
                new ApplicationUser { Id = 4, UserName = "gone", FullName = "C Gone", IsActive = false });
            db.UserRoles.AddRange(new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = 2, RoleId = 5 }, new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = 4, RoleId = 5 }, new Microsoft.AspNetCore.Identity.IdentityUserRole<int> { UserId = 3, RoleId = 6 });
            db.Permissions.Add(new Permission { PermissionId = 9, Name = "Correspondence.Approve", ResourceName = "Correspondence", ActionName = "Approve" });
            db.RolePermissionGrants.AddRange(new RolePermissionGrant { RoleId = 5, PermissionId = 9 }, new RolePermissionGrant { RoleId = 6, PermissionId = 9, IsActive = false });
            db.SaveChanges();
        }
        var services = new ServiceCollection();
        services.AddScoped<PEMSDbContext>(_ => PemsDbContextFactory.CreateInMemory(name));
        await using var root = services.BuildServiceProvider();
        var options = await new UserOptionsProvider(root.GetRequiredService<IServiceScopeFactory>()).LoadAsync(
            new DataSourceRequest("en", [], "sara", new Dictionary<string, string?> { ["value"] = "id", ["withEmployee"] = "true", ["firstWithPermission"] = "Correspondence.Approve" }), default);
        Assert.Equal(["2", "1"], options.Select(o => o.Value));
    }

    [Fact]
    public void A_list_sorted_by_the_id_names_the_column_once()
    {
        Assert.Equal(["[Name] DESC", "[LetterId] ASC"], RecordGridProvider.WithId(["[Name] DESC"], "[LetterId]"));
        Assert.Equal(["[Name] DESC", "[LetterId] DESC"], RecordGridProvider.WithId(["[Name] DESC", "[LetterId] DESC"], "[LetterId]"));
        Assert.Equal(["[LetterId] ASC", "[Name] ASC"], RecordGridProvider.WithId(["[LetterId] ASC", "[Name] ASC", "[LetterId] DESC"], "[LetterId]"));
        Assert.Equal(["[LetterIdOld] ASC", "[LetterId] ASC"], RecordGridProvider.WithId(["[LetterIdOld] ASC"], "[LetterId]"));
    }

    [Fact]
    public void Several_letters_of_the_list_are_chosen_at_once()
        => Assert.True((bool?)ShippedDefinitions.Payload("page", "letters")["regions"]!["content"]!.AsArray().Single(x => (string?)x!["id"] == "list").Opts()["selectable"]);

    /// <summary>SCRUM-1249: the gauge has one value and no series, so its label is the centre label; every other chart names its series.</summary>
    [Fact]
    public void Every_chart_of_the_cartable_report_is_named_and_says_when_it_is_empty()
    {
        var charts = ShippedDefinitions.Payload("page", "letter-cartable-report")["regions"]!.AsObject().SelectMany(x => x.Value!.AsArray())
            .Where(x => (string?)x!["component"] == "def:entity-chart").Select(x => x.Opts()).ToList();
        Assert.Equal(4, charts.Count);
        Assert.All(charts, chart => Assert.NotNull(chart["emptyText"]?["fa"]));
        var gauge = Assert.Single(charts, chart => (string?)chart["kind"] == "gauge");
        Assert.Equal("onTimePercent", (string?)gauge["valueField"]);
        Assert.NotNull(gauge["centerLabel"]?["fa"]);
        Assert.All(charts.Where(chart => chart != gauge), chart => Assert.NotNull(chart["series"]?[0]?["name"]?["fa"]));
    }
}
