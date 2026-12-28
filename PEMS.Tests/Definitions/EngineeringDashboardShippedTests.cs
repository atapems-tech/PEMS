using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (B8b): the engineering dashboard is a definition over the models of the documents: the totals, the health score, the quality lists and the discipline risk of the deleted operations, under the view right of the documents and the discipline of the user.</summary>
public sealed class EngineeringDashboardShippedTests
{
    private static readonly string[] Shown = ["eng-dash-summary", "eng-dash-most-rejected", "eng-dash-revision-pressure", "eng-dash-attention", "eng-dash-discipline-risk"];

    private static Dictionary<string, object?> Document(int id, string? discipline, int issues) => ShippedRows.Row(("id", id), ("documentNo", "D-" + id), ("status", "Draft"), ("disciplineName", discipline), ("vendorName", null), ("issues", issues));
    private static Dictionary<string, object?> Outcome(int id, int runs, int rejected, string first) => ShippedRows.Row(("id", id), ("runs", runs), ("rejected", rejected), ("firstStatus", first));

    // 1: three rejections; 2: four revisions after the first issue; 3: approved at once; 4: never sent, without a discipline or a revision
    private static ShippedRows Rows(int total = 4) => new(DateTime.Now, new()
    {
        ["eng-dash-documents"] = [Document(1, "Mechanical", 2), Document(2, "Mechanical", 5), Document(3, "Electrical", 1), Document(4, null, 0)],
        ["eng-doc-outcomes"] = [Outcome(1, 2, 3, "Rejected"), Outcome(3, 1, 0, "Completed"), Outcome(99, 1, 9, "Rejected")],   // 99 is a document this user does not see
        ["eng-dash-counts"] = [ShippedRows.Row(("total", total), ("approved", total / 4), ("pending", total / 4), ("rejected", 1), ("frozen", 0), ("overdue", total / 2))],
    });

    private static string Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture)!;
    private static string Line(Dictionary<string, object?> row, params string[] columns) => string.Join("|", columns.Select(c => Text(row[c])));

    [Fact]
    public void The_totals_give_the_health_score_and_the_rates()
    {
        // approved 1/4, pending 1/4, overdue 2/4, at risk 2/4: (0.1125 + 0.15 + 0.1 + 0.075) * 100 = 43.75
        Assert.Equal("4|1|1|1|0|2|44|50 %|25.0%", Line(Assert.Single(Rows().Read("eng-dash-summary")), "total", "approved", "pending", "rejected", "frozen", "overdue", "healthScore", "firstPassRate", "approvedRate"));

        var empty = new ShippedRows(DateTime.Now, new() { ["eng-dash-documents"] = [], ["eng-doc-outcomes"] = [], ["eng-dash-counts"] = [ShippedRows.Row(("total", 0), ("approved", 0), ("pending", 0), ("rejected", 0), ("frozen", 0), ("overdue", 0))] });
        Assert.Equal("0|55|N/A|0.0%", Line(Assert.Single(empty.Read("eng-dash-summary")), "total", "healthScore", "firstPassRate", "approvedRate"));
    }

    [Fact]
    public void The_lists_hold_the_rejected_and_the_revised_documents()
    {
        string[] columns = ["documentId", "documentNo", "discipline", "vendor", "rejections", "revisions", "firstPass"];
        Assert.Equal(["1|D-1|Mechanical|-|3|1|No"], Rows().Read("eng-dash-most-rejected").Select(r => Line(r, columns)));
        Assert.Equal(["2|D-2|Mechanical|-|0|4|-", "1|D-1|Mechanical|-|3|1|No"], Rows().Read("eng-dash-revision-pressure").Select(r => Line(r, columns)));   // the first issue is no revision
        Assert.Equal(["2"], Rows().Read("eng-dash-revision-pressure", ("minRevisionCount", "2")).Select(r => Text(r["documentId"])));
        Assert.Equal(["1|3 rejection(s)|Critical", "2|Revision pressure|Critical"], Rows().Read("eng-dash-attention").Select(r => Line(r, "documentId", "reason", "severity")));
    }

    [Fact]
    public void The_risk_of_a_discipline_is_worked_out_from_its_documents()
        // Mechanical: 1 of 2 rejected * 55 + 5 revisions / 2 * 10 = 52.5; a document without a discipline is in no line
        => Assert.Equal(["Mechanical|2|3|2.5|52", "Electrical|1|0|0.0|0"], Rows().Read("eng-dash-discipline-risk").Select(r => Line(r, "discipline", "documents", "rejections", "averageRevisions", "riskScore")));

    [Fact]
    public void The_lists_are_as_long_as_before()
        => Assert.Equal([10, 10, 6, 8], Shown.Skip(1).Select(s => (int)Payload(s)["parameters"]!["stages"]!.AsArray().Single(stage => stage!["limit"] is not null)!["limit"]!));

    /// <summary>Who may not see every discipline reads the documents of the own one and those without one, in the lists and in the counts; the runs of the approvals only ever reach the documents that are left.</summary>
    [Theory]
    [InlineData("eng-dash-documents")]
    [InlineData("eng-dash-counts")]
    public void The_documents_are_the_active_ones_of_the_disciplines_the_user_may_see(string source)
    {
        var where = Payload(source)["parameters"]!["where"]!;
        Assert.True((bool?)where["is-active"]);
        var scope = where["$when"]![0]!;
        Assert.Equal("EngineeringDocuments.ViewAllDisciplines", (string?)scope["without"]);
        var allowed = scope["where"]!["$or"]!.AsArray();
        Assert.Equal(3, allowed.Count);
        Assert.Equal("$userDisciplines", (string?)allowed[0]!["discipline"]);
        Assert.True(allowed[1]!.AsObject().ContainsKey("discipline") && allowed[1]!["discipline"] is null);
        Assert.Equal(EngineeringDocumentAccessShippedTests.NoEmployee, allowed[2]!.ToJsonString());   // a user without an employee is not held to a discipline, as before
    }

    /// <summary>SCRUM-1385: another discipline chosen by a user held to the own one changes nothing: the chosen one narrows who may see them all, and a user who is no employee.</summary>
    [Fact]
    public void A_chosen_discipline_narrows_only_who_is_not_held_to_one()
    {
        var where = Payload("eng-dash-documents")["parameters"]!["where"]!.AsObject();
        Assert.True(RecordWhereWhen.Shape(where["$when"]));
        string? Asked(string name) => name == "disciplineId" ? "7" : null;

        var all = RecordWhereWhen.Apply(where, Asked, new HashSet<string> { "EngineeringDocuments.ViewAllDisciplines" })!;
        Assert.Equal(2, all["$or"]!.AsArray().Count);
        Assert.Equal("param:disciplineId", (string?)all["$or"]![0]!["discipline"]);

        var held = RecordWhereWhen.Apply(where, Asked)!;
        Assert.Equal("$userDisciplines", (string?)held["$or"]![0]!["discipline"]);
        var chosen = Assert.Single(held["$all"]!.AsArray())!["$or"]!.AsArray();
        Assert.Equal(EngineeringDocumentAccessShippedTests.NoEmployee.Replace("notExists", "exists", StringComparison.Ordinal), chosen[2]!.ToJsonString());   // true for every employee, so the choice does not narrow the own discipline
        Assert.Null(RecordWhereWhen.Apply(where, null)!["$all"]);
    }

    [Theory]
    [InlineData("""[{ "with": "Order.ViewAll", "where": { "a": 1 } }]""", true)]
    [InlineData("""[{ "with": "Order.ViewAll", "param": "p", "given": true, "where": { "a": 1 } }]""", true)]
    [InlineData("""[{ "with": "Order.ViewAll", "given": true, "where": { "a": 1 } }]""", false)]
    [InlineData("""[{ "with": "all", "where": { "a": 1 } }]""", false)]
    [InlineData("""[{ "where": { "a": 1 } }]""", false)]
    public void A_right_stands_alone_or_beside_a_parameter(string when, bool valid)
    {
        var where = new JsonObject { ["$when"] = JsonNode.Parse(when) };
        Assert.Equal(valid, RecordWhereWhen.Shape(where["$when"]));
    }

    [Fact]
    public void Every_source_and_the_page_ask_the_view_right_of_the_documents()
    {
        foreach (var source in Shown.Concat(["eng-dash-documents", "eng-doc-outcomes", "eng-dash-quality", "eng-dash-quality-totals", "eng-dash-counts"]))
            Assert.Equal("EngineeringDocuments.View", (string?)Payload(source)["permission"]);
        Assert.Equal("EngineeringDocuments.View", (string?)ShippedDefinitions.Payload("page", "engineering-dashboard")["permission"]);
    }

    private static JsonObject Payload(string source) => ShippedDefinitions.Payload("data-source", source);
}
