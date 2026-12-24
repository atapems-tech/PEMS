using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1105: the discipline workspaces, their totals and their vendor documents are definitions. The counts are those of the deleted queries: active documents and equipment, the tasks that are not
/// completed, and every vendor document that names the discipline by its id or by its code.
/// </summary>
public sealed class DisciplineWorkspaceShippedTests
{
    private static Dictionary<string, object?> R(params (string, object?)[] columns) => ShippedRows.Row(columns);

    private static ShippedRows Rows() => new(DateTime.Now, new()
    {
        ["dw-document-counts"] = [R(("disciplineId", 1), ("documents", 5), ("pending", 2))],
        ["dw-equipment-counts"] = [R(("disciplineId", 1), ("equipment", 7))],
        ["dw-task-counts"] = [R(("disciplineId", 1), ("open", 3), ("overdue", 1))],
        ["dw-vdr-counts"] = [R(("discipline", 1), ("items", 2)), R(("discipline", 2), ("items", 1))],
        ["dw-vdr-code-counts"] = [R(("discipline-code", "ME"), ("items", 1))]
    })
    {
        Answers = new(StringComparer.Ordinal)
        {
            ["dw-rows"] = asked => new[] { R(("disciplineId", 1), ("code", "ME"), ("name", "Mechanical"), ("active", true)), R(("disciplineId", 2), ("code", "EL"), ("name", "Electrical"), ("active", true)),
                R(("disciplineId", 3), ("code", "OLD"), ("name", "Old"), ("active", false)) }.Where(r => asked.GetValueOrDefault("id") is not { } id || r["disciplineId"]!.ToString() == id)
        }
    };

    [Fact]
    public void The_list_holds_the_active_disciplines_with_their_totals()
    {
        var rows = Rows().Read("discipline-workspaces-grid");

        Assert.Equal(["ME", "EL"], rows.Select(r => (string?)r["code"]));
        string Totals(int at) => string.Join(",", new[] { "documentsCount", "pendingDocumentsCount", "equipmentCount", "vDRItemsCount", "openTasksCount", "overdueTasksCount" }.Select(c => Convert.ToInt32(rows[at][c])));
        Assert.Equal("5,2,7,3,3,1", Totals(0));   // two vendor documents by id and one by code
        Assert.Equal("0,0,0,1,0,0", Totals(1));   // nothing counted is 0, not empty
    }

    [Fact]
    public void The_totals_of_one_workspace_need_its_id()
    {
        var one = Assert.Single(Rows().Read("dw-summary", ("id", "1")));
        Assert.Equal(("ME - Mechanical", 5, 3), ((string?)one["title"], Convert.ToInt32(one["documents"]), Convert.ToInt32(one["vdrItems"])));
        Assert.Empty(Rows().Read("dw-summary"));
        Assert.Empty(Rows().Read("dw-summary", ("id", "404")));
    }

    [Fact]
    public void The_counts_read_the_rows_the_deleted_queries_read()
    {
        Assert.Equal("""{"IsActive":true}""", Where("dw-document-counts"));
        Assert.Equal("""{"in":["Submitted","Checked"]}""", Payload("dw-document-counts")["parameters"]!["measures"]![1]!["where"]!["Status"]!.ToJsonString());
        Assert.Equal("""{"IsActive":true}""", Where("dw-equipment-counts"));
        Assert.Equal("""{"IsActive":true,"Status":{"ne":"Completed"}}""", Where("dw-task-counts"));
        Assert.Equal("""{"discipline":{"null":false}}""", Where("dw-vdr-counts"));   // switched-off ones too, as the totals always counted them
        // by code only what the id did not count already
        Assert.Equal("""{"id":"discipline","code":"discipline-code"}""", Payload("dw-vdr-code-counts")["parameters"]!["where"]!["notExists"]!["match"]!.ToJsonString());
    }

    [Fact]
    public void The_vendor_documents_are_the_first_fifty_active_ones_by_id_or_by_code()
    {
        var parameters = Payload("dw-vdr-items")["parameters"]!;
        Assert.Null(parameters["limit"]);   // SCRUM-1384: every row, paged
        Assert.True((bool?)parameters["where"]!["is-active"]);
        Assert.Equal("param:projectId?", (string?)parameters["where"]!["project"]);
        Assert.Equal("param:id", (string?)parameters["where"]!["$or"]![0]!["discipline"]);
        Assert.Equal("param:id", (string?)parameters["where"]!["$or"]![1]!["exists"]!["where"]!["id"]);
    }

    [Fact]
    public void Every_source_and_page_asks_the_workspace_right()
    {
        foreach (var source in new[] { "discipline-workspaces-grid", "dw-rows", "dw-totals", "dw-summary", "dw-vdr-items", "dw-document-counts", "dw-equipment-counts", "dw-task-counts", "dw-vdr-counts", "dw-vdr-code-counts" })
            Assert.Equal("DisciplineWorkspace.View", (string?)Payload(source)["permission"]);
        foreach (var page in new[] { "discipline-workspaces", "discipline-workspace" })
            Assert.Equal("DisciplineWorkspace.View", (string?)ShippedDefinitions.Payload("page", page)["permission"]);
    }

    /// <summary>The choices of a data book ask no permission of their own, as before: the model opens the key and the label of its three lookups, and only the active vendors and equipment.</summary>
    [Theory]
    [InlineData("mdb-vendor-options", "Vendor", "vendor-id", "IsActive")]
    [InlineData("mdb-equipment-options", "Equipment", "equipment-id", "IsActive")]
    [InlineData("mdb-po-options", "PurchaseOrder", "po-id", null)]
    public void The_choices_of_a_data_book_are_read_through_its_model(string source, string entity, string field, string? active)
    {
        var payload = Payload(source);
        Assert.Null(payload["permission"]);
        Assert.Equal((entity, "documents.mdb", field, active), ((string?)payload["parameters"]!["entity"], (string?)payload["parameters"]!["model"], (string?)payload["parameters"]!["field"], (string?)payload["parameters"]!["active"]));
        var model = ShippedDefinitions.ContainerPayload("model", "documents.mdb");
        Assert.Contains("read", model["access"]!["everyone"]!.AsArray().Select(r => (string?)r));
        Assert.Equal("model", (string?)model["fields"]!.AsArray().Single(f => (string?)f!["slug"] == field)!["labelWith"]);
    }

    private static JsonObject Payload(string source) => ShippedDefinitions.Payload("data-source", source);
    private static string Where(string source) => Payload(source)["parameters"]!["where"]!.ToJsonString();
}
