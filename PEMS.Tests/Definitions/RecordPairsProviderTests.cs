using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (wave 2, Tasks): the small read inputs the task manager needed: the cells of a matrix of pairs (<c>record-pairs</c>), one row about the reader (<c>user-row</c>),
/// a count of every child row (<c>everyRow</c>), the text of a computed value (<c>texts</c>), and the grid's <c>asStored</c> and second names of added columns.</summary>
public sealed class RecordPairsProviderTests
{
    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    [Fact]
    public void The_parameters_of_a_matrix_of_pairs_are_checked()
    {
        var provider = new RecordPairsProvider(null!);
        Assert.Equal("record-pairs", provider.Key);
        const string pair = """ "pair": { "recordType": "wq.step", "from": "from-status", "to": "to-status", "where": { "space": "param:id" } } """;
        Assert.Empty(provider.ValidateParameters(Json($$"""{ "recordType": "wq.status", "where": { "space": "param:id" }, "sort": ["sort-order", "-name"], "label": "name", {{pair}}, "id": "id" }"""))); Assert.Contains(provider.ValidateParameters(Json($$"""{ "label": "name", {{pair}} }""")), e => e.Pointer == "/recordType");
        Assert.Contains(provider.ValidateParameters(Json($$"""{ "recordType": "wq.status", {{pair}} }""")), e => e.Pointer == "/label"); Assert.Contains(provider.ValidateParameters(Json("""{ "recordType": "wq.status", "label": "name" }""")), e => e.Pointer == "/pair");
        Assert.Contains(provider.ValidateParameters(Json("""{ "recordType": "wq.status", "label": "name", "pair": { "recordType": "wq.step", "from": "from-status" } }""")), e => e.Pointer == "/pair"); Assert.Contains(provider.ValidateParameters(Json($$"""{ "recordType": "wq.status", "label": "name", {{pair}}, "sort": [] }""")), e => e.Pointer == "/sort");
        Assert.Contains(provider.ValidateParameters(Json($$"""{ "recordType": "wq.status", "label": "name", {{pair}}, "id": "not a name" }""")), e => e.Pointer == "/id"); Assert.Contains(provider.ValidateParameters(Json($$"""{ "recordType": "wq.status", "label": "name", {{pair}}, "other": 1 }""")), e => e.Pointer == "/other");
    }

    [Fact]
    public void The_cells_are_every_ordered_pair_of_two_different_rows_with_whether_a_pair_row_joins_them()
    {
        var cells = RecordPairsProvider.Cells([(1, "To do"), (2, "Doing"), (3, "Done")], new HashSet<(int, int)> { (1, 2), (2, 3) }, 7);
        Assert.Equal(6, cells.Count);
        Assert.Equal(new[] { "1>2", "1>3", "2>1", "2>3", "3>1", "3>2" }, cells.Select(c => $"{c["from"]}>{c["to"]}"));
        Assert.Equal(new[] { "true", "false", "false", "true", "false", "false" }, cells.Select(c => c["allowed"]));
        Assert.Equal("To do", cells[0]["fromLabel"]);
        Assert.Equal("Doing", cells[0]["toLabel"]);
        Assert.All(cells, c => Assert.Equal(7, c["id"]));
        Assert.Empty(RecordPairsProvider.Cells([(1, "Only")], new HashSet<(int, int)>(), null));
    }

    [Fact]
    public void The_row_about_the_reader_has_checked_columns()
    {
        var provider = new UserRowProvider(null!);
        Assert.Equal("user-row", provider.Key);
        Assert.Empty(provider.ValidateParameters(Json("""{ "computed": [ { "name": "isAdmin", "expression": "hasRole('SystemAdmin')" }, { "name": "notice", "expression": "user.employee == null", "texts": { "true": { "fa": "پیوند ندارد", "en": "Not linked" } } } ] }""")));
        Assert.Contains(provider.ValidateParameters(Json("{ }")), e => e.Pointer == "/computed");
        Assert.Contains(provider.ValidateParameters(Json("""{ "computed": [ { "name": "x", "gate": "lead" } ] }""")), e => e.Pointer == "/computed"); Assert.Contains(provider.ValidateParameters(Json("""{ "computed": [ { "name": "x", "expression": "true" } ], "recordType": "wq.item" }""")), e => e.Pointer == "/recordType");
    }

    [Fact]
    public void A_computed_value_is_shown_as_its_text_in_the_readers_language()
    {
        var column = Json("""{ "name": "role", "expression": "row.code", "texts": { "Lead": { "fa": "سرپرست", "en": "Lead" }, "true": { "fa": "بله", "en": "Yes" } } }""");
        Assert.Equal("سرپرست", RecordReadColumns.Text(column, "Lead", "fa-IR"));
        Assert.Equal("Lead", RecordReadColumns.Text(column, "Lead", "en-US"));
        Assert.Equal("Member", RecordReadColumns.Text(column, "Member", "fa-IR"));   // a value without a text shows itself
        Assert.Equal("Yes", RecordReadColumns.Text(column, true, "en"));
        Assert.Null(RecordReadColumns.Text(column, false, "en"));                    // a flag that is off and has no text shows nothing
        Assert.Null(RecordReadColumns.Text(column, null, "en"));
        Assert.Equal(5, RecordReadColumns.Text(Json("""{ "name": "n", "expression": "1" }"""), 5, "en"));

        var rows = new List<Dictionary<string, object?>> { new() { ["id"] = 1, ["code"] = "Lead" } };
        RecordReadColumns.FillComputed(rows, new JsonArray(column.DeepClone()), new Dictionary<string, object?>(), [], DateTime.Now, "fa");
        Assert.Equal("سرپرست", rows[0]["role"]);

        var errors = new List<DefinitionFieldError>();
        RecordReadColumns.Check(Json("""{ "computed": [ { "name": "a", "expression": "row.code", "texts": { "x": "plain" } } ] }"""), [], errors);
        Assert.Contains(errors, e => e.Pointer == "/computed/0/texts");
    }

    [Fact]
    public void A_count_may_total_every_child_row_and_a_grid_may_read_as_stored()
    {
        Assert.True(RecordReadColumns.EveryRow(Json("""{ "name": "open", "recordType": "wq.item", "parent": "space", "everyRow": true }"""))); Assert.False(RecordReadColumns.EveryRow(Json("""{ "name": "open", "recordType": "wq.item", "parent": "space" }""")));
        var errors = new List<DefinitionFieldError>();
        RecordReadColumns.Check(Json("""{ "counts": [ { "name": "open", "recordType": "wq.item", "parent": "space", "everyRow": true } ] }"""), [], errors);
        Assert.Empty(errors);
        RecordReadColumns.Check(Json("""{ "counts": [ { "name": "open", "recordType": "wq.item", "parent": "space", "everyRow": "yes" } ] }"""), [], errors);
        Assert.Contains(errors, e => e.Pointer == "/counts/0/everyRow");

        // a membership of the grid's where may ask for an active employee, as a row access rule does
        Assert.True(RecordFilter.IsWhere(Json("""{ "exists": { "model": "wq.member", "match": { "space": "id" }, "employee": "employee", "activeEmployee": true } }""")));
        Assert.False(RecordFilter.IsWhere(Json("""{ "exists": { "model": "wq.member", "match": { "space": "id" }, "employee": "employee", "activeEmployee": "yes" } }""")));

        var grid = new RecordGridProvider(null!);
        Assert.Empty(grid.ValidateParameters(Json("""{ "recordType": "wq.item", "fields": ["name"], "asStored": true, "computed": [ { "name": "nameText", "expression": "row.name" } ], "as": { "code": "name", "shown": "nameText" } }""")));
        Assert.Contains(grid.ValidateParameters(Json("""{ "recordType": "wq.item", "fields": ["name"], "asStored": "yes" }""")), e => e.Pointer == "/asStored"); Assert.Contains(grid.ValidateParameters(Json("""{ "recordType": "wq.item", "fields": ["name"], "as": { "shown": "missing" } }""")), e => e.Pointer == "/as");
    }

    [Fact]
    public void A_lookup_to_an_entity_may_have_to_exist()
    {
        var mustExist = Json("""{ "where": { "IsActive": true }, "message": { "fa": "کارمند یافت نشد", "en": "Employee not found" } }""");
        var parameters = new List<object?>();
        var entity = ("[dbo].[Employees]", "[EmployeeId]", (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["EmployeeId"] = "[EmployeeId]", ["IsActive"] = "[IsActive]" });
        Assert.Equal("SELECT TOP (1) [EmployeeId] FROM [dbo].[Employees] WHERE [EmployeeId] = @p0 AND [IsActive] = @p1;", RecordWrites.EntityLookupSql(entity, mustExist, 7, parameters));
        Assert.Equal(new object?[] { 7, true }, parameters);
        Assert.Null(RecordWrites.EntityLookupSql(null, mustExist, 7, []));                                                          // an unknown entity finds nothing
        Assert.Null(RecordWrites.EntityLookupSql(entity, Json("""{ "where": { "Unknown": 1 }, "message": { "fa": "x", "en": "x" } }"""), 7, []));   // nor does an unknown property

    }

    [Fact]
    public void A_label_template_read_through_the_model_covers_its_properties()
    {
        Assert.Equal(new[] { "EmployeeId", "FirstName", "IsActive", "LastName", "{FirstName} {LastName}" }, EntityOptionsProvider.ThroughModel("EmployeeId", "{FirstName} {LastName}", "IsActive").OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(new[] { "DepartmentId", "Name" }, EntityOptionsProvider.ThroughModel("DepartmentId", "Name", null).OrderBy(x => x, StringComparer.Ordinal));
    }
}
