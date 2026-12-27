using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1381: who sees a file of the AI intake queue, without a database: a holder of the review right every file, the uploader the own ones, anyone else none (the actions on rows: IntakeRightsSqlTests).</summary>
public sealed class IntakeRightsShippedTests
{
    private const string Right = "AIExtraction.View|EngineeringDocuments.Create|Contracts.Create";

    private static RecordType Shipped(string model, string[] held, params RecordType[] targets)
    {
        var type = ModelRecords.Parse("ai", model, ShippedDefinitions.Payload("model", "ai." + model));
        using var db = PemsDbContextFactory.CreateInMemory("intake-rights-" + Guid.NewGuid());
        Assert.Empty(ModelAdoptions.Register(type, EntityCatalog.Default(), db.Model));   // the columns of the adopted table, as at start
        return type with { RowBound = new RowAccessBound(held.ToHashSet(), new Dictionary<string, AdoptedTable?>()) { Targets = targets.ToDictionary(t => t.Key, t => t) } };
    }

    private static string? Condition(RecordType type, string? user)
    {
        var count = 0;
        return RecordRowAccess.Condition(type, ["Clerk"], user, _ => "@p" + count++.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_review_right_opens_every_file()
        => Assert.Null(Condition(Shipped("file", ["AIExtraction.View"]), "sara"));

    [Fact]
    public void Without_the_right_a_user_sees_the_own_files_of_the_queue_only()
    {
        var file = Shipped("file", []);
        var sql = Condition(file, "sara")!;
        Assert.Contains(RecordSql.Column(file, "uploaded-by") + " IN (SELECT u.[EmployeeId]", sql);
        Assert.Contains(" AND " + RecordSql.Column(file, "intake-stage") + " IS NOT NULL", sql);
        Assert.DoesNotContain(" OR ", sql);
        Assert.Contains("1 = 0", Condition(file, null)!);   // no user, no file
    }

    [Fact]
    public void A_classification_is_seen_with_its_file()
    {
        var sql = Condition(Shipped("classification", [], Shipped("file", [])), "sara")!;
        Assert.Contains(" IN (SELECT ", sql);
        Assert.Contains("u.[EmployeeId]", sql);
        Assert.DoesNotContain("u.[EmployeeId]", Condition(Shipped("classification", [], Shipped("file", ["AIExtraction.View"])), "sara")!);
        Assert.Contains("1 = 0", Condition(Shipped("classification", ["AIExtraction.View"]), "sara")!);   // the file is not known: closed
    }

    /// <summary>The queue, and a file by its address: no source sets the rule of the model aside.</summary>
    [Theory]
    [InlineData("intake-queue-read")]
    [InlineData("intake-file")]
    [InlineData("intake-classification")]
    [InlineData("intake-summary")]
    public void A_source_of_the_queue_leaves_the_rows_to_the_model(string source)
    {
        var parameters = (JsonObject)ShippedDefinitions.Payload("data-source", source)["parameters"]!;
        Assert.Null(parameters["permission"]);
        Assert.Null(parameters["allRows"]);
    }

    [Theory]
    [InlineData("intake-route")]
    [InlineData("intake-reject")]
    public void A_decision_names_the_right_and_reads_the_file_first(string action)
    {
        var payload = ShippedDefinitions.Payload("action", action);
        Assert.Equal((Right, Right), ((string?)payload["permission"], (string?)ShippedDefinitions.Payload("form", action)["permission"]));
        var steps = payload["parameters"]!["steps"]!.AsArray();
        Assert.Equal(("record.read", "ai.file"), ((string?)steps[0]!["handler"], (string?)steps[0]!["parameters"]!["recordType"]));
        Assert.All(steps.Where(s => ((string?)s!["parameters"]!["recordType"])?.StartsWith("ai.", StringComparison.Ordinal) == true), s =>
        {
            Assert.Null(s!["parameters"]!["permission"]);
            Assert.Null(s["parameters"]!["allRows"]);
        });
    }

    [Fact]
    public void The_pages_and_their_links_name_the_same_right()
    {
        foreach (var page in new[] { "intake", "intake-review" }) Assert.Equal(Right, (string?)ShippedDefinitions.Payload("page", page)["permission"]);
        // SCRUM-1387: the link follows the right of its page; in the administration menu it is only for who sees that menu
        var link = Assert.Single(ShippedDefinitions.ContainerPayload("model", "ai.file")["menu"]!["links"]!.AsArray(), l => (string?)l!["page"] == "intake")!;
        Assert.Equal(("admin.sub.ai", "SystemAdmin"), ((string?)link["in"], (string?)Assert.Single(link["roles"]!.AsArray())));
        var intro = Assert.Single(ShippedDefinitions.Payload("page", "eng-intel")["regions"]!["content"]!.AsArray(), r => (string?)r!["id"] == "intro")!;
        Assert.Equal(Right, (string?)intro["permission"]);
    }
}
