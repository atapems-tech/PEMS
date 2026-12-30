using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1105: the list and the totals of the discipline workspaces, run over given rows, and the choices of a data book that need no right of their own.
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

    /// <summary>The choices of a data book ask no permission of their own: the model opens the key and the label of its three lookups, and only the active vendors and equipment.</summary>
    [Theory]
    [InlineData("mdb-vendor-options", "supply.vendor", "vendor-id")]
    [InlineData("mdb-equipment-options", "assets.equipment", "equipment-id")]
    [InlineData("mdb-po-options", "supply.purchase-order", "po-id")]
    public void The_choices_of_a_data_book_are_read_through_its_model(string source, string options, string field)
    {
        var payload = ShippedDefinitions.Payload("data-source", source);
        Assert.Null(payload["permission"]);
        Assert.Equal((options, "documents.mdb", field), ((string?)payload["parameters"]!["model"], (string?)payload["parameters"]!["fieldOf"], (string?)payload["parameters"]!["field"]));
        var model = ShippedDefinitions.ContainerPayload("model", "documents.mdb");
        Assert.Contains("read", model["access"]!["everyone"]!.AsArray().Select(r => (string?)r));
        Assert.Equal("model", (string?)model["fields"]!.AsArray().Single(f => (string?)f!["slug"] == field)!["labelWith"]);
    }
}
