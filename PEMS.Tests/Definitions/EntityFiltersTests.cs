using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1104: the shared filter grammar of the entity providers is the grid's (f.field=op:value) over the readable properties of a registered entity only; a fixed where may use the operator form.</summary>
public sealed class EntityFiltersTests
{
    // ClientName is a property of Project that this registration does not make readable
    private static readonly EntityRegistration Projects = new EntityCatalog()
        .Add<Project>("ProjectId", e => e.Readable("ProjectName", "Status", "IsActive", "CreatedDate")).Get("Project")!;

    private static readonly List<Project> Rows =
    [
        new() { ProjectId = 1, ProjectName = "Alpha", Status = "Open", IsActive = true, CreatedDate = new DateTime(2026, 1, 10), ClientName = "A" },
        new() { ProjectId = 2, ProjectName = "Beta", Status = "Closed", IsActive = true, CreatedDate = new DateTime(2026, 2, 10), ClientName = "B" },
        new() { ProjectId = 3, ProjectName = "Gamma", Status = "Completed", IsActive = false, CreatedDate = new DateTime(2026, 3, 10), ClientName = "C" },
        new() { ProjectId = 4, ProjectName = "Delta", Status = "Open", IsActive = true, CreatedDate = new DateTime(2026, 4, 10), ClientName = "D" },
    ];

    private static int[] Ids(IEnumerable<Project> rows) => rows.Select(p => p.ProjectId).Order().ToArray();

    [Fact]
    public void Grid_filters_on_readable_properties_are_applied_with_every_operator()
    {
        Assert.Equal([1, 2, 4], Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, [new GridFilter("status", "in", "Open,Closed")])));
        Assert.Equal([2, 3], Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, [new GridFilter("status", "ne", "Open")])));
        Assert.Equal([3, 4], Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, [new GridFilter("createdDate", "gte", "2026-03-01")])));
        Assert.Equal([4], Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, [new GridFilter("createdDate", "gte", "2026-03-01"), new GridFilter("isActive", "eq", "true")])));
        // a definition's PascalCase name and the key work too; no filter leaves the query as it was
        Assert.Equal([1], Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, [new GridFilter("ProjectId", "eq", "1")])));
        Assert.Equal([1, 2, 3, 4], Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, [])));
    }

    [Fact]
    public void A_filter_on_a_property_that_is_not_readable_or_does_not_exist_is_refused_not_ignored()
    {
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Rows.AsQueryable(), Projects, [new GridFilter("clientName", "eq", "A")]).ToList());
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Rows.AsQueryable(), Projects, [new GridFilter("nope", "eq", "A")]).ToList());
        Assert.Throws<GridQueryException>(() => EntityFilters.Predicate<Project>(Projects, [new GridFilter("clientName", "eq", "A")]));
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Rows.AsQueryable(), Projects, [new GridFilter("createdDate", "gte", "not a date")]).ToList());
    }

    [Fact]
    public void The_predicate_of_several_filters_selects_the_same_rows_as_applying_them()
    {
        GridFilter[] filters = [new("status", "in", "Open,Completed"), new("isActive", "eq", "true")];
        var predicate = EntityFilters.Predicate<Project>(Projects, filters)!.Compile();
        Assert.Equal(Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, filters)), Ids(Rows.Where(predicate)));
        Assert.Equal([1, 4], Ids(Rows.Where(predicate)));
        Assert.Null(EntityFilters.Predicate<Project>(Projects, []));
    }

    [Fact]
    public void The_operator_form_of_a_fixed_where_becomes_grid_filters_and_plain_values_stay_with_the_caller()
    {
        var where = JsonNode.Parse("""{ "IsActive": true, "Status": { "notIn": ["Closed", "Completed"] }, "ProjectName": { "in": ["Alpha", "Delta"] }, "CreatedDate": { "lt": "2026-04-01" } }""") as JsonObject;
        var filters = EntityFilters.FromWhere(where);
        Assert.Equal([new GridFilter("Status", "ne", "Closed"), new GridFilter("Status", "ne", "Completed"), new GridFilter("ProjectName", "in", "Alpha,Delta"), new GridFilter("CreatedDate", "lt", "2026-04-01")], filters);
        Assert.Equal([1], Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, filters)));
        Assert.True(EntityFilters.IsOperatorForm(where!["Status"]));
        Assert.False(EntityFilters.IsOperatorForm(where["IsActive"]));
        Assert.Empty(EntityFilters.FromWhere(null));
        // $now is the time of the read, so "created before now" keeps every row of the past
        var beforeNow = EntityFilters.FromWhere(JsonNode.Parse("""{ "CreatedDate": { "lt": "$now" } }""") as JsonObject);
        Assert.Equal([1, 2, 3, 4], Ids(EntityFilters.Apply(Rows.AsQueryable(), Projects, beforeNow)));
    }

    [Fact]
    public void A_fixed_where_is_checked_before_it_is_used()
    {
        string[] Codes(string json) => EntityFilters.Validate(Projects, JsonNode.Parse(json) as JsonObject, "/where").Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "IsActive": true, "Status": { "notIn": ["Closed"] }, "CreatedDate": { "gte": "2026-01-01" } }"""));
        Assert.Equal(["/where/ClientName not-readable"], Codes("""{ "ClientName": "A" }"""));
        Assert.Equal(["/where/Status/like unknown-operator"], Codes("""{ "Status": { "like": "O" } }"""));
        Assert.Equal(["/where/Status/gt wrong-type"], Codes("""{ "Status": { "gt": "O" } }"""));
        Assert.Equal(["/where/Status/in wrong-type"], Codes("""{ "Status": { "in": [] } }"""));
        Assert.Equal(["/where/Status/in wrong-type"], Codes("""{ "Status": { "in": ["a,b"] } }"""));
        Assert.Equal(["/where/CreatedDate/gte not-readable"], Codes("""{ "CreatedDate": { "gte": "soon" } }"""));
        Assert.Equal(["/where/IsActive not-readable"], Codes("""{ "IsActive": "maybe" }"""));
        Assert.Equal(["/where/Status required"], Codes("""{ "Status": { } }"""));
        Assert.Empty(EntityFilters.Validate(Projects, null, "/where"));
    }

    // SCRUM-1051 (E1): the "has no related rows" test on a list navigation, as the vendor list counts its overdue VDR items (open, planned before now, never submitted)
    private static readonly EntityCatalog Vdr = new EntityCatalog()
        .Add<VDRItem>("DocumentId", e => e.Readable("WorkflowStatus", "PlannedFirstIssueDate", "VendorId"))
        .Add<VDRSubmission>("VDRSubmissionId", e => e.Readable("VDRItemId", "ReviewCategory"));   // VendorTransmittalNo is a property this registration does not make readable

    private static readonly EntityRegistration VdrItems = Vdr.Get("VDRItem")!;

    private static readonly List<VDRItem> Items =
    [
        new() { DocumentId = 1, WorkflowStatus = "Planned", PlannedFirstIssueDate = new DateTime(2026, 1, 1) },
        new() { DocumentId = 2, WorkflowStatus = "Planned", PlannedFirstIssueDate = new DateTime(2026, 1, 1), Submissions = [new() { VDRSubmissionId = 20, VDRItemId = 2, ReviewCategory = "B" }] },
        new() { DocumentId = 3, WorkflowStatus = "Closed", PlannedFirstIssueDate = new DateTime(2026, 1, 1) },
        new() { DocumentId = 4, WorkflowStatus = "Planned", PlannedFirstIssueDate = null },
        new() { DocumentId = 5, WorkflowStatus = "Planned", PlannedFirstIssueDate = new DateTime(2026, 1, 1), Submissions = [new() { VDRSubmissionId = 50, VDRItemId = 5, ReviewCategory = "A" }] },
    ];

    private static int[] ItemIds(IEnumerable<VDRItem> rows) => rows.Select(v => v.DocumentId).Order().ToArray();

    [Fact]
    public void None_keeps_the_rows_without_related_rows_and_combines_with_the_other_operators()
    {
        var overdue = EntityFilters.FromWhere(JsonNode.Parse("""{ "WorkflowStatus": { "ne": "Closed" }, "PlannedFirstIssueDate": { "lt": "$now" }, "Submissions": { "none": true } }""") as JsonObject);
        Assert.Contains(new GridFilter("Submissions", EntityFilters.None, ""), overdue);
        Assert.Equal([1], ItemIds(EntityFilters.Apply(Items.AsQueryable(), VdrItems, overdue, Vdr)));
        // with conditions: no related row that matches them (item 5 has a submission, but not of category B)
        var noB = EntityFilters.FromWhere(JsonNode.Parse("""{ "Submissions": { "none": { "ReviewCategory": "B" } } }""") as JsonObject);
        Assert.Equal([1, 3, 4, 5], ItemIds(EntityFilters.Apply(Items.AsQueryable(), VdrItems, noB, Vdr)));
        var noAorB = EntityFilters.FromWhere(JsonNode.Parse("""{ "Submissions": { "none": { "ReviewCategory": { "in": ["A", "B"] } } } }""") as JsonObject);
        Assert.Equal([1, 3, 4], ItemIds(EntityFilters.Apply(Items.AsQueryable(), VdrItems, noAorB, Vdr)));
        // the predicate (a filtered count) selects the same rows
        var predicate = EntityFilters.Predicate<VDRItem>(VdrItems, overdue, Vdr)!.Compile();
        Assert.Equal([1], ItemIds(Items.Where(predicate)));
    }

    [Fact]
    public void None_is_refused_on_anything_but_a_navigation_to_a_registered_entity_and_its_conditions_use_the_related_readable_properties_only()
    {
        // a related condition on a property the related registration does not make readable
        var hidden = EntityFilters.FromWhere(JsonNode.Parse("""{ "Submissions": { "none": { "VendorTransmittalNo": "T-1" } } }""") as JsonObject);
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Items.AsQueryable(), VdrItems, hidden, Vdr).ToList());
        // the related entity is not registered in this catalog
        var itemsOnly = new EntityCatalog().Add<VDRItem>("DocumentId", e => e.Readable("WorkflowStatus"));
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Items.AsQueryable(), itemsOnly.Get("VDRItem")!, [new GridFilter("Submissions", EntityFilters.None, "")], itemsOnly).ToList());
        // not a list navigation
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Items.AsQueryable(), VdrItems, [new GridFilter("WorkflowStatus", EntityFilters.None, "")], Vdr).ToList());

        string[] Codes(string json, EntityCatalog catalog) => EntityFilters.Validate(catalog.Get("VDRItem")!, JsonNode.Parse(json) as JsonObject, "/where", catalog).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "Submissions": { "none": true }, "WorkflowStatus": { "ne": "Closed" } }""", Vdr));
        Assert.Empty(Codes("""{ "Submissions": { "none": { "ReviewCategory": { "in": ["A", "B"] } } } }""", Vdr));
        Assert.Equal(["/where/Submissions/none/VendorTransmittalNo not-readable"], Codes("""{ "Submissions": { "none": { "VendorTransmittalNo": "T-1" } } }""", Vdr));
        Assert.Equal(["/where/Submissions not-readable"], Codes("""{ "Submissions": { "none": true } }""", itemsOnly));
        Assert.Equal(["/where/WorkflowStatus not-readable"], Codes("""{ "WorkflowStatus": { "none": true } }""", Vdr));
        Assert.Equal(["/where/Submissions wrong-type"], Codes("""{ "Submissions": { "none": true, "eq": 1 } }""", Vdr));
        Assert.Equal(["/where/Submissions/none wrong-type"], Codes("""{ "Submissions": { "none": false } }""", Vdr));
        Assert.Equal(["/where/Submissions/none wrong-type"], Codes("""{ "Submissions": { "none": { } } }""", Vdr));
    }
}
