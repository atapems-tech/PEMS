using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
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

    // SCRUM-1051 (E1): the "has no related rows" test on a list navigation, as a list counts its overdue parents (open, planned before now, never submitted)
    private static readonly EntityCatalog ParentCatalog = new EntityCatalog()
        .Add<ParentRow>("DocumentId", e => e.Readable("WorkflowStatus", "PlannedFirstIssueDate", "VendorId"))
        .Add<ChildRow>("ChildRowId", e => e.Readable("ParentRowId", "ReviewCategory"));   // VendorTransmittalNo is a property this registration does not make readable

    private static readonly EntityRegistration ParentRows = ParentCatalog.Get("ParentRow")!;

    private static readonly List<ParentRow> Items =
    [
        new() { DocumentId = 1, WorkflowStatus = "Planned", PlannedFirstIssueDate = new DateTime(2026, 1, 1) },
        new() { DocumentId = 2, WorkflowStatus = "Planned", PlannedFirstIssueDate = new DateTime(2026, 1, 1), Submissions = [new() { ChildRowId = 20, ParentRowId = 2, ReviewCategory = "B" }] },
        new() { DocumentId = 3, WorkflowStatus = "Closed", PlannedFirstIssueDate = new DateTime(2026, 1, 1) },
        new() { DocumentId = 4, WorkflowStatus = "Planned", PlannedFirstIssueDate = null },
        new() { DocumentId = 5, WorkflowStatus = "Planned", PlannedFirstIssueDate = new DateTime(2026, 1, 1), Submissions = [new() { ChildRowId = 50, ParentRowId = 5, ReviewCategory = "A" }] },
    ];

    private static int[] ItemIds(IEnumerable<ParentRow> rows) => rows.Select(v => v.DocumentId).Order().ToArray();

    [Fact]
    public void None_keeps_the_rows_without_related_rows_and_combines_with_the_other_operators()
    {
        var overdue = EntityFilters.FromWhere(JsonNode.Parse("""{ "WorkflowStatus": { "ne": "Closed" }, "PlannedFirstIssueDate": { "lt": "$now" }, "Submissions": { "none": true } }""") as JsonObject);
        Assert.Contains(new GridFilter("Submissions", EntityFilters.None, ""), overdue);
        Assert.Equal([1], ItemIds(EntityFilters.Apply(Items.AsQueryable(), ParentRows, overdue, ParentCatalog)));
        // with conditions: no related row that matches them (item 5 has a submission, but not of category B)
        var noB = EntityFilters.FromWhere(JsonNode.Parse("""{ "Submissions": { "none": { "ReviewCategory": "B" } } }""") as JsonObject);
        Assert.Equal([1, 3, 4, 5], ItemIds(EntityFilters.Apply(Items.AsQueryable(), ParentRows, noB, ParentCatalog)));
        var noAorB = EntityFilters.FromWhere(JsonNode.Parse("""{ "Submissions": { "none": { "ReviewCategory": { "in": ["A", "B"] } } } }""") as JsonObject);
        Assert.Equal([1, 3, 4], ItemIds(EntityFilters.Apply(Items.AsQueryable(), ParentRows, noAorB, ParentCatalog)));
        // the predicate (a filtered count) selects the same rows
        var predicate = EntityFilters.Predicate<ParentRow>(ParentRows, overdue, ParentCatalog)!.Compile();
        Assert.Equal([1], ItemIds(Items.Where(predicate)));
    }

    [Fact]
    public void None_is_refused_on_anything_but_a_navigation_to_a_registered_entity_and_its_conditions_use_the_related_readable_properties_only()
    {
        // a related condition on a property the related registration does not make readable
        var hidden = EntityFilters.FromWhere(JsonNode.Parse("""{ "Submissions": { "none": { "VendorTransmittalNo": "T-1" } } }""") as JsonObject);
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Items.AsQueryable(), ParentRows, hidden, ParentCatalog).ToList());
        // the related entity is not registered in this catalog
        var itemsOnly = new EntityCatalog().Add<ParentRow>("DocumentId", e => e.Readable("WorkflowStatus"));
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Items.AsQueryable(), itemsOnly.Get("ParentRow")!, [new GridFilter("Submissions", EntityFilters.None, "")], itemsOnly).ToList());
        // not a list navigation
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Items.AsQueryable(), ParentRows, [new GridFilter("WorkflowStatus", EntityFilters.None, "")], ParentCatalog).ToList());

        string[] Codes(string json, EntityCatalog catalog) => EntityFilters.Validate(catalog.Get("ParentRow")!, JsonNode.Parse(json) as JsonObject, "/where", catalog).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "Submissions": { "none": true }, "WorkflowStatus": { "ne": "Closed" } }""", ParentCatalog));
        Assert.Empty(Codes("""{ "Submissions": { "none": { "ReviewCategory": { "in": ["A", "B"] } } } }""", ParentCatalog));
        Assert.Equal(["/where/Submissions/none/VendorTransmittalNo not-readable"], Codes("""{ "Submissions": { "none": { "VendorTransmittalNo": "T-1" } } }""", ParentCatalog));
        Assert.Equal(["/where/Submissions not-readable"], Codes("""{ "Submissions": { "none": true } }""", itemsOnly));
        Assert.Equal(["/where/WorkflowStatus not-readable"], Codes("""{ "WorkflowStatus": { "none": true } }""", ParentCatalog));
        Assert.Equal(["/where/Submissions wrong-type"], Codes("""{ "Submissions": { "none": true, "eq": 1 } }""", ParentCatalog));
        Assert.Equal(["/where/Submissions/none wrong-type"], Codes("""{ "Submissions": { "none": false } }""", ParentCatalog));
        Assert.Equal(["/where/Submissions/none wrong-type"], Codes("""{ "Submissions": { "none": { } } }""", ParentCatalog));
    }

    // SCRUM-1177: a path through a reference (B7's crew members of active crews) and the signed-in user's values (B5's "my" rows)
    private static readonly EntityCatalog Crews = new EntityCatalog()
        .Add<Crew>("CrewId", e => e.Readable("Code", "IsActive"))                              // Name is a property of Crew this registration does not make readable
        .Add<CrewMember>("CrewMemberId", e => e.Readable("CrewId", "EmployeeId", "IsActive"));

    private static readonly EntityRegistration Members = Crews.Get("CrewMember")!;

    private static readonly Crew ActiveCrew = new() { CrewId = 1, Code = "C1", Name = "One", IsActive = true };
    private static readonly Crew RetiredCrew = new() { CrewId = 2, Code = "C2", Name = "Two", IsActive = false };

    private static readonly List<CrewMember> CrewRows =
    [
        new() { CrewMemberId = 1, CrewId = 1, Crew = ActiveCrew, EmployeeId = 7, IsActive = true },
        new() { CrewMemberId = 2, CrewId = 1, Crew = ActiveCrew, EmployeeId = 8, IsActive = true },
        new() { CrewMemberId = 3, CrewId = 2, Crew = RetiredCrew, EmployeeId = 7, IsActive = true },
    ];

    private static int[] MemberIds(IEnumerable<CrewMember> rows) => rows.Select(m => m.CrewMemberId).Order().ToArray();

    [Fact]
    public void A_path_goes_through_a_reference_to_a_registered_entity_and_filters_on_its_readable_field()
    {
        var active = EntityFilters.FromWhere(JsonNode.Parse("""{ "Crew.IsActive": true, "IsActive": true }""") as JsonObject);
        Assert.Equal(new GridFilter("Crew.IsActive", "eq", "true"), Assert.Single(active));   // the plain IsActive stays the caller's equality
        Assert.Equal([1, 2], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, active, Crews)));
        var notC1 = EntityFilters.FromWhere(JsonNode.Parse("""{ "Crew.Code": { "ne": "C1" } }""") as JsonObject);
        Assert.Equal([3], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, notC1, Crews)));
        // the grid address may name a path as well (f.crew.isActive=eq:false); it is held to the same readable fields
        Assert.Equal([3], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, [new GridFilter("crew.isActive", "eq", "false")], Crews)));
        // the predicate (a filtered count) selects the same rows
        var predicate = EntityFilters.Predicate<CrewMember>(Members, active, Crews)!.Compile();
        Assert.Equal([1, 2], MemberIds(CrewRows.Where(predicate)));
        Assert.True(EntityFilters.IsFilterForm("Crew.IsActive", JsonValue.Create(true)));
        Assert.False(EntityFilters.IsFilterForm("IsActive", JsonValue.Create(true)));
    }

    [Fact]
    public void A_path_is_refused_unless_the_key_is_readable_here_the_field_is_readable_there_and_the_entity_is_registered()
    {
        var keyHidden = new EntityCatalog().Add<Crew>("CrewId", e => e.Readable("IsActive")).Add<CrewMember>("CrewMemberId", e => e.Readable("EmployeeId"));
        var membersOnly = new EntityCatalog().Add<CrewMember>("CrewMemberId", e => e.Readable("CrewId"));
        // a field the related registration does not make readable
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(CrewRows.AsQueryable(), Members, [new GridFilter("Crew.Name", "eq", "One")], Crews).ToList());
        // the key of the reference (CrewId) is not readable on the member
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(CrewRows.AsQueryable(), keyHidden.Get("CrewMember")!, [new GridFilter("Crew.IsActive", "eq", "true")], keyHidden).ToList());
        // the related entity is not registered
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(CrewRows.AsQueryable(), membersOnly.Get("CrewMember")!, [new GridFilter("Crew.IsActive", "eq", "true")], membersOnly).ToList());
        // not a reference
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(CrewRows.AsQueryable(), Members, [new GridFilter("IsActive.Value", "eq", "true")], Crews).ToList());

        string[] Codes(string json, EntityCatalog catalog) => EntityFilters.Validate(catalog.Get("CrewMember")!, JsonNode.Parse(json) as JsonObject, "/where", catalog).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "Crew.IsActive": true, "Crew.Code": { "in": ["C1", "C2"] } }""", Crews));
        Assert.Equal(["/where/Crew.Name not-readable"], Codes("""{ "Crew.Name": "One" }""", Crews));
        Assert.Equal(["/where/Crew.IsActive/gt wrong-type"], Codes("""{ "Crew.IsActive": { "gt": true } }""", Crews));
        Assert.Equal(["/where/Crew.IsActive not-readable"], Codes("""{ "Crew.IsActive": true }""", keyHidden));
        Assert.Equal(["/where/Crew.IsActive not-readable"], Codes("""{ "Crew.IsActive": true }""", membersOnly));
    }

    [Fact]
    public void Signed_in_user_values_are_resolved_on_the_server_and_an_address_filter_cannot_supply_or_widen_them()
    {
        var mine = JsonNode.Parse("""{ "EmployeeId": "$user.employeeId", "IsActive": true }""") as JsonObject;
        var seven = new SignedInUser(7, "user7");
        var filters = EntityFilters.FromWhere(mine, seven);
        Assert.Equal(new GridFilter("EmployeeId", "eq", "7"), Assert.Single(filters));
        Assert.Equal([1, 3], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, filters, Crews)));
        // an address filter is added to the fixed ones, so it can only narrow them: asking for another employee gives nothing
        Assert.Empty(EntityFilters.Apply(CrewRows.AsQueryable(), Members, [.. filters, new GridFilter("employeeId", "eq", "8")], Crews));
        // the address cannot name the user value: there "$user.employeeId" is plain text, which is not a whole number
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(CrewRows.AsQueryable(), Members, [new GridFilter("employeeId", "eq", EntityFilters.UserEmployeeId)], Crews).ToList());

        // a user without an employee (or no user at all): eq keeps nothing, ne keeps every row
        var guest = new SignedInUser(null, "guest");
        Assert.Empty(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(mine, guest), Crews));
        Assert.Empty(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(mine), Crews));
        Assert.Empty(CrewRows.Where(EntityFilters.Predicate<CrewMember>(Members, EntityFilters.FromWhere(mine, guest), Crews)!.Compile()));
        var notMine = JsonNode.Parse("""{ "EmployeeId": { "ne": "$user.employeeId" } }""") as JsonObject;
        Assert.Equal([2], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(notMine, seven), Crews)));
        Assert.Equal([1, 2, 3], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(notMine, guest), Crews)));
        Assert.True(EntityFilters.IsFilterForm("EmployeeId", JsonValue.Create(EntityFilters.UserEmployeeId)));
        Assert.Equal("user7", seven.Value(EntityFilters.UserName));

        // the employee id fits a whole-number property, the user name a text one; only eq and ne take them
        string[] Codes(string json) => EntityFilters.Validate(Members, JsonNode.Parse(json) as JsonObject, "/where", Crews).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "EmployeeId": "$user.employeeId", "Crew.Code": { "ne": "$user.name" } }"""));
        Assert.Equal(["/where/EmployeeId wrong-type"], Codes("""{ "EmployeeId": "$user.name" }"""));
        Assert.Equal(["/where/EmployeeId/gt wrong-type"], Codes("""{ "EmployeeId": { "gt": "$user.employeeId" } }"""));
    }

    [Fact]
    public void The_application_user_id_is_a_signed_in_user_value_too()   // SCRUM-1054 (B10): "$user.id", the application user id (B5: AssignedByApplicationUserId = my user id)
    {
        var mine = JsonNode.Parse("""{ "EmployeeId": "$user.id" }""") as JsonObject;
        var user7 = new SignedInUser(null, "user7", 7);
        Assert.Equal(new GridFilter("EmployeeId", "eq", "7"), Assert.Single(EntityFilters.FromWhere(mine, user7)));
        Assert.Equal([1, 3], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(mine, user7), Crews)));
        Assert.Equal("7", user7.Value(EntityFilters.UserId));
        Assert.True(EntityFilters.IsUserValue(JsonValue.Create(EntityFilters.UserId)));
        // a user without an id (or no user): eq keeps nothing, ne keeps every row; the address cannot name it (plain text there, not a whole number)
        Assert.Empty(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(mine, new SignedInUser(7, "user7")), Crews));
        Assert.Empty(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(mine), Crews));
        var notMine = JsonNode.Parse("""{ "EmployeeId": { "ne": "$user.id" } }""") as JsonObject;
        Assert.Equal([2], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(notMine, user7), Crews)));
        Assert.Equal([1, 2, 3], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, EntityFilters.FromWhere(notMine, new SignedInUser(7, "user7")), Crews)));
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(CrewRows.AsQueryable(), Members, [new GridFilter("employeeId", "eq", EntityFilters.UserId)], Crews).ToList());
        // it fits a whole-number property only, with eq and ne only
        string[] Codes(string json) => EntityFilters.Validate(Members, JsonNode.Parse(json) as JsonObject, "/where", Crews).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "EmployeeId": "$user.id" }"""));
        Assert.Equal(["/where/Crew.Code wrong-type"], Codes("""{ "Crew.Code": "$user.id" }"""));
        Assert.Equal(["/where/EmployeeId/lt wrong-type"], Codes("""{ "EmployeeId": { "lt": "$user.id" } }"""));
    }

    [Fact]
    public void A_read_grant_filters_on_its_fields_only()   // SCRUM-1171: Fields<T> treats the granted fields, and only them, as readable
    {
        var granted = new EntityCatalog().Add<Project>("ProjectId", e => e.Read("Project.View").Readable("ProjectName", "Status", "IsActive", "CreatedDate").ReadFields("Report.View", "Status")).Get("Project")!;
        var fields = granted.ReadGrants![0].Fields;
        Assert.Equal(["ProjectId", "Status"], fields.Order(StringComparer.Ordinal));
        Assert.Equal([1, 2, 4], Ids(EntityFilters.Apply(Rows.AsQueryable(), granted, [new GridFilter("status", "in", "Open,Closed")], readable: fields)));
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Rows.AsQueryable(), granted, [new GridFilter("createdDate", "gte", "2026-03-01")], readable: fields).ToList());
        Assert.Throws<GridQueryException>(() => EntityFilters.Predicate<Project>(granted, [new GridFilter("isActive", "eq", "true")], readable: fields));
        Assert.NotNull(EntityFilters.Predicate<Project>(granted, [new GridFilter("status", "ne", "Open")], readable: fields));
        Assert.Equal([4], Ids(EntityFilters.Apply(Rows.AsQueryable(), granted, [new GridFilter("createdDate", "gte", "2026-03-01"), new GridFilter("isActive", "eq", "true")])));   // the full read: unchanged
        // a path (SCRUM-1177) goes through a navigation, which a grant never covers
        var crews = new EntityCatalog().Add<Crew>("CrewId", e => e.Readable("Code", "IsActive"))
            .Add<CrewMember>("CrewMemberId", e => e.Read("Crews.View").Readable("CrewId", "EmployeeId", "IsActive").ReadFields("WorkOrder.View", "CrewId", "IsActive"));
        var member = crews.Get("CrewMember")!;
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(CrewRows.AsQueryable(), member, [new GridFilter("Crew.IsActive", "eq", "true")], crews, member.ReadGrants![0].Fields).ToList());
        Assert.Equal([1, 2], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), member, [new GridFilter("Crew.IsActive", "eq", "true")], crews)));   // the full read: unchanged
    }

    // SCRUM-1177: a computed comparison of fields of the same row (MinimumQuantity is a property this registration does not make readable)
    private static readonly EntityCatalog Stocks = new EntityCatalog()
        .Add<MaterialStock>("MaterialStockId", e => e.Readable("OnHandQuantity", "ReservedQuantity", "ReorderPoint", "IsActive"));

    private static readonly EntityRegistration Stock = Stocks.Get("MaterialStock")!;

    private static readonly List<MaterialStock> StockRows =
    [
        new() { MaterialStockId = 1, OnHandQuantity = 10m, ReservedQuantity = 2m, ReorderPoint = 5m, IsActive = true },     // 8 available: above the reorder point
        new() { MaterialStockId = 2, OnHandQuantity = 6m, ReservedQuantity = 3m, ReorderPoint = 5m, IsActive = true },      // 3: at or below
        new() { MaterialStockId = 3, OnHandQuantity = 4m, ReservedQuantity = 0m, ReorderPoint = null, IsActive = true },    // no reorder point: the comparison is false
        new() { MaterialStockId = 4, OnHandQuantity = 1m, ReservedQuantity = 0m, ReorderPoint = 2m, IsActive = false },
    ];

    private static int[] StockIds(IEnumerable<MaterialStock> rows) => rows.Select(s => s.MaterialStockId).Order().ToArray();

    [Fact]
    public void A_computed_comparison_of_readable_fields_filters_the_rows_the_expression_engine_would_keep()
    {
        var low = EntityFilters.FromWhere(JsonNode.Parse("""{ "$expr": "OnHandQuantity - ReservedQuantity <= ReorderPoint", "IsActive": true }""") as JsonObject);
        Assert.Equal(new GridFilter("$expr", "computed", "OnHandQuantity - ReservedQuantity <= ReorderPoint"), Assert.Single(low));   // the plain IsActive stays the caller's equality
        Assert.Equal([2, 4], StockIds(EntityFilters.Apply(StockRows.AsQueryable(), Stock, low, Stocks)));
        Assert.Equal([2], StockIds(EntityFilters.Apply(StockRows.AsQueryable(), Stock, [.. low, new GridFilter("isActive", "eq", "true")], Stocks)));
        Assert.Equal([2, 4], StockIds(StockRows.Where(EntityFilters.Predicate<MaterialStock>(Stock, low, Stocks)!.Compile())));
        // a "not" around a comparison with a null side keeps the row, as the engine's "not false" does; names are matched in any case
        var notLow = EntityFilters.FromWhere(JsonNode.Parse("""{ "$expr": "not (onHandQuantity - reservedQuantity <= reorderPoint)" }""") as JsonObject);
        Assert.Equal([1, 3], StockIds(EntityFilters.Apply(StockRows.AsQueryable(), Stock, notLow, Stocks)));
        Assert.True(EntityFilters.IsFilterForm("$expr", JsonValue.Create("IsActive")));

        // under a read grant the expression reads the granted fields only
        var granted = new HashSet<string>(["OnHandQuantity", "ReservedQuantity"]);
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(StockRows.AsQueryable(), Stock, low, Stocks, granted).ToList());
        // the address cannot name a computed comparison: there "$expr" is an unknown field
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(StockRows.AsQueryable(), Stock, [new GridFilter("$expr", "eq", "IsActive")], Stocks).ToList());
        // a path reaches the related row's fields: crews that are not active
        var retired = EntityFilters.FromWhere(JsonNode.Parse("""{ "Crew.$expr": "IsActive == false" }""") as JsonObject);
        Assert.Equal([3], MemberIds(EntityFilters.Apply(CrewRows.AsQueryable(), Members, retired, Crews)));
    }

    [Fact]
    public void A_computed_comparison_is_checked_with_the_definition_and_refused_when_the_database_cannot_run_it()
    {
        string[] Codes(string json, EntityRegistration entity, EntityCatalog catalog)
            => EntityFilters.Validate(entity, JsonNode.Parse(json) as JsonObject, "/where", catalog).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes("""{ "$expr": "OnHandQuantity - ReservedQuantity <= coalesce(ReorderPoint, 0) and IsActive" }""", Stock, Stocks));
        Assert.Equal(["/where/$expr unknown-variable"], Codes("""{ "$expr": "MinimumQuantity > 0" }""", Stock, Stocks));
        Assert.Equal(["/where/$expr not-translatable"], Codes("""{ "$expr": "OnHandQuantity % 2 == 0" }""", Stock, Stocks));
        Assert.Equal(["/where/$expr not-translatable"], Codes("""{ "$expr": "OnHandQuantity / ReservedQuantity > 1" }""", Stock, Stocks));
        Assert.Equal(["/where/$expr type"], Codes("""{ "$expr": "OnHandQuantity + 1" }""", Stock, Stocks));
        Assert.Equal(["/where/$expr syntax"], Codes("""{ "$expr": "OnHandQuantity >" }""", Stock, Stocks));
        Assert.Equal(["/where/$expr wrong-type"], Codes("""{ "$expr": 5 }""", Stock, Stocks));
        Assert.Empty(Codes("""{ "Crew.$expr": "IsActive and Code != 'C1'" }""", Members, Crews));
        Assert.Equal(["/where/Crew.$expr unknown-variable"], Codes("""{ "Crew.$expr": "Name == 'One'" }""", Members, Crews));
    }

    // SCRUM-1194: an OR group, the null test and a value read through another entity (the MDB that holds a document's project, the related document that is empty or the given one)
    [Fact]
    public void An_or_group_keeps_the_rows_that_pass_one_branch_and_the_null_test_keeps_the_rows_without_a_value()
    {
        var openOrUndated = EntityFilters.FromWhere(JsonNode.Parse("""{ "$or": [ { "PlannedFirstIssueDate": { "null": true } }, { "WorkflowStatus": "Closed" } ] }""") as JsonObject);
        Assert.Equal([3, 4], ItemIds(EntityFilters.Apply(Items.AsQueryable(), ParentRows, openOrUndated, ParentCatalog)));
        Assert.Equal([3, 4], ItemIds(Items.Where(EntityFilters.Predicate<ParentRow>(ParentRows, openOrUndated, ParentCatalog)!.Compile())));
        // the rest of the where is ANDed with the group
        var andOpen = EntityFilters.FromWhere(JsonNode.Parse("""{ "WorkflowStatus": { "ne": "Closed" }, "$or": [ { "PlannedFirstIssueDate": { "null": true } }, { "DocumentId": 1 } ] }""") as JsonObject);
        Assert.Equal([1, 4], ItemIds(EntityFilters.Apply(Items.AsQueryable(), ParentRows, andOpen, ParentCatalog)));
        // null: true keeps the empty ones, false the ones with a value
        Assert.Equal([4], ItemIds(EntityFilters.Apply(Items.AsQueryable(), ParentRows, EntityFilters.FromWhere(JsonNode.Parse("""{ "PlannedFirstIssueDate": { "null": true } }""") as JsonObject), ParentCatalog)));
        Assert.Equal([1, 2, 3, 5], ItemIds(EntityFilters.Apply(Items.AsQueryable(), ParentRows, EntityFilters.FromWhere(JsonNode.Parse("""{ "PlannedFirstIssueDate": { "null": false } }""") as JsonObject), ParentCatalog)));
        // a parameter in a branch is bound like any other: "no related document, or the given one"
        var bound = EntityFilters.BindParams(JsonNode.Parse("""{ "$or": [ { "PlannedFirstIssueDate": { "null": true } }, { "DocumentId": "param:id" } ] }""") as JsonObject, _ => "2");
        Assert.Equal([2, 4], ItemIds(EntityFilters.Apply(Items.AsQueryable(), ParentRows, EntityFilters.FromWhere(bound), ParentCatalog)));
        Assert.True(EntityFilters.IsFilterForm(EntityFilters.OrKey, new JsonArray()));
        Assert.Equal(["Status", "PlannedFirstIssueDate", "DocumentId"], EntityFilters.EntryNames(JsonNode.Parse("""{ "Status": "x", "$or": [ { "PlannedFirstIssueDate": { "null": true } }, { "DocumentId": 1 } ] }""") as JsonObject).ToArray());
        // a branch is filtered with the same rights: a property it may not read is refused, not ignored
        var hidden = EntityFilters.FromWhere(JsonNode.Parse("""{ "$or": [ { "Status": "Open" }, { "ClientName": "A" } ] }""") as JsonObject);
        Assert.Throws<GridQueryException>(() => EntityFilters.Apply(Rows.AsQueryable(), Projects, hidden).ToList());
    }

    [Fact]
    public void An_or_group_the_null_test_and_a_lookup_are_checked_before_they_are_used()
    {
        string[] Codes(EntityRegistration entity, string json, bool allowParams = true, EntityCatalog? catalog = null)
            => EntityFilters.Validate(entity, JsonNode.Parse(json) as JsonObject, "/where", catalog ?? ParentCatalog, allowParams).Select(e => e.Pointer + " " + e.Code).ToArray();
        Assert.Empty(Codes(ParentRows, """{ "$or": [ { "PlannedFirstIssueDate": { "null": true } }, { "DocumentId": "param:id" } ] }"""));
        Assert.Empty(Codes(Projects, """{ "Status": { "null": false } }""", catalog: new EntityCatalog()));
        Assert.Equal(["/where/CreatedDate/null wrong-type"], Codes(Projects, """{ "CreatedDate": { "null": true } }""", catalog: new EntityCatalog()));   // always has a value
        Assert.Equal(["/where/Status/null wrong-type"], Codes(Projects, """{ "Status": { "null": "yes" } }""", catalog: new EntityCatalog()));
        Assert.Equal(["/where/$or wrong-type"], Codes(ParentRows, """{ "$or": [ { "WorkflowStatus": "Closed" } ] }"""));               // one branch is no group
        Assert.Equal(["/where/$or wrong-type"], Codes(ParentRows, """{ "$or": [ { "WorkflowStatus": "Closed" }, { } ] }"""));
        Assert.Equal(["/where/$or wrong-type"], Codes(ParentRows, """{ "$or": { "WorkflowStatus": "Closed" } }"""));
        Assert.Equal(["/where/$or/1/$or wrong-type"], Codes(ParentRows, """{ "$or": [ { "WorkflowStatus": "Closed" }, { "$or": [ { "DocumentId": 1 }, { "DocumentId": 2 } ] } ] }"""));
        Assert.Equal(["/where/$or/1 wrong-type"], Codes(ParentRows, """{ "$or": [ { "WorkflowStatus": "Closed" }, { "DocumentId": "param:id?" } ] }"""));   // a dropped branch would widen the group
        Assert.Equal(["/where/$or/1/ClientName not-readable"], Codes(Projects, """{ "$or": [ { "Status": "Open" }, { "ClientName": "A" } ] }""", catalog: new EntityCatalog()));

        // a lookup: eq or ne, in a grid or options where only, a readable property of the same type, a required parameter or a key value
        const string lookup = """{ "DocumentId": { "eq": { "entity": "ChildRow", "key": "param:s", "property": "ParentRowId" } } }""";
        Assert.Empty(Codes(ParentRows, lookup));
        Assert.Empty(Codes(ParentRows, """{ "DocumentId": { "ne": { "entity": "ChildRow", "key": 20, "property": "ParentRowId" } } }"""));
        Assert.Equal(["/where/DocumentId/eq wrong-type"], Codes(ParentRows, lookup, allowParams: false));   // a row rule, an aggregate: never resolved there
        Assert.Equal(["/where/DocumentId/gt wrong-type"], Codes(ParentRows, """{ "DocumentId": { "gt": { "entity": "ChildRow", "key": "param:s", "property": "ParentRowId" } } }"""));
        Assert.Equal(["/where/DocumentId/eq/entity unknown-entity"], Codes(ParentRows, """{ "DocumentId": { "eq": { "entity": "Nope", "key": "param:s", "property": "ParentRowId" } } }"""));
        Assert.Equal(["/where/DocumentId/eq/property not-readable"], Codes(ParentRows, """{ "DocumentId": { "eq": { "entity": "ChildRow", "key": "param:s", "property": "VendorTransmittalNo" } } }"""));
        Assert.Equal(["/where/DocumentId/eq/property wrong-type"], Codes(ParentRows, """{ "DocumentId": { "eq": { "entity": "ChildRow", "key": "param:s", "property": "ReviewCategory" } } }"""));
        Assert.Equal(["/where/DocumentId/eq/key wrong-type"], Codes(ParentRows, """{ "DocumentId": { "eq": { "entity": "ChildRow", "key": "param:s?", "property": "ParentRowId" } } }"""));
        Assert.Equal(["/where/DocumentId/eq/key wrong-type"], Codes(ParentRows, """{ "DocumentId": { "eq": { "entity": "ChildRow", "key": "abc", "property": "ParentRowId" } } }"""));
    }

    [Fact]
    public async Task A_lookup_is_replaced_by_the_value_it_reads_and_a_missing_value_reads_no_row()
    {
        var where = JsonNode.Parse("""{ "IsActive": true, "$or": [ { "Status": { "null": true } }, { "ProjectId": { "eq": { "entity": "Mdb", "key": "5", "property": "ProjectId" } } } ] }""")!.AsObject();
        Assert.True(EntityFilters.HasLookup(where));
        Assert.False(EntityFilters.HasLookup(JsonNode.Parse("""{ "ProjectId": { "eq": 5 } }""")));
        var asked = new List<string>();
        var resolved = await EntityFilters.ResolveLookupsAsync(where, (entity, key, property) => { asked.Add($"{entity}/{key}/{property}"); return Task.FromResult<string?>("3"); });
        Assert.Equal(["Mdb/5/ProjectId"], asked);
        Assert.Equal("""{"IsActive":true,"$or":[{"Status":{"null":true}},{"ProjectId":{"eq":"3"}}]}""", resolved!.ToJsonString());
        Assert.Contains("entity", where.ToJsonString());   // the definition's where is left as it was
        Assert.Null(await EntityFilters.ResolveLookupsAsync(where, (_, _, _) => Task.FromResult<string?>(null)));
    }
}
