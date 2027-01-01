using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch A; P8): the parts a record where takes beyond field to value and the operator form: request parameters, the day of the read, the user words, <c>$or</c>,
/// <c>exists</c> / <c>notExists</c> and one level through a lookup. Each case gives a where and expects the SQL condition and its parameters; a where of the old grammar reads as before.
/// </summary>
public sealed class RecordWhereTests
{
    private const string Item = """
        { "fields": [
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "due-date", "type": "date", "title": { "fa": "موعد", "en": "Due" } },
            { "slug": "assigned-to", "type": "number", "title": { "fa": "مسئول", "en": "Assignee" } },
            { "slug": "owner-user", "type": "text", "title": { "fa": "کاربر", "en": "User" } },
            { "slug": "department", "type": "number", "title": { "fa": "واحد", "en": "Department" } },
            { "slug": "sprint", "type": "number", "title": { "fa": "اسپرینت", "en": "Sprint" } },
            { "slug": "work-space", "type": "lookup", "target": "wq.space", "title": { "fa": "فضا", "en": "Space" } } ] }
        """;

    private const string Space = """
        { "fields": [
            { "slug": "key", "type": "text", "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "owner-department", "type": "number", "title": { "fa": "واحد", "en": "Department" } } ] }
        """;

    private static RecordModel Type() => ModelRecords.Parse("wq", "item", Item);

    private static (string Sql, List<object?> Parameters) Read(string where, string? user = "sara", Action<RecordFilter>? setup = null)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(Type(), parameters);
        setup?.Invoke(filter);
        filter.Fixed(JsonNode.Parse(where)!.AsObject(), user);
        return (filter.Sql, parameters);
    }

    [Fact]
    public void A_text_on_a_lookup_to_a_model_is_the_key_of_the_target_row()   // SCRUM-1425: as on a lookup to a model
    {
        var (sql, parameters) = Read("""{ "work-space": "STAFF", "title": "A" }""");
        Assert.Equal($" WHERE [work-space] = (SELECT TOP (1) [id] FROM {RecordSql.Quoted("wq.space")} WHERE [record-key] = @p0) AND [title] = @p1", sql);
        Assert.Equal(["STAFF", "A"], parameters);
        Assert.Equal(" WHERE [work-space] = @p0", Read("""{ "work-space": "7" }""").Sql);
    }

    [Fact]
    public void A_where_of_field_and_value_is_read()
    {
        var (sql, parameters) = Read("""{ "title": "Pump", "sprint": null, "assigned-to": { "notIn": [3, 4] }, "owner-user": "$user" }""");
        Assert.Equal(" WHERE [title] = @p0 AND [sprint] IS NULL AND ([assigned-to] IS NULL OR [assigned-to] NOT IN (@p1, @p2)) AND [owner-user] = @p3", sql);
        Assert.Equal(new object?[] { "Pump", 3, 4, "sara" }, parameters);
    }

    [Fact]
    public void A_stamp_kept_in_utc_is_asked_and_shown_in_local_time()   // SCRUM-1498: one clock
    {
        var local = new DateTime(2026, 3, 3, 0, 30, 0, DateTimeKind.Local);
        var (_, parameters) = Read("""{ "created-at": { "gte": "2026-03-03T00:30:00" }, "due-date": "2026-03-03" }""");
        Assert.Equal(new object?[] { local.ToUniversalTime(), new DateTime(2026, 3, 3) }, parameters);
        Assert.Equal(local, RecordFields.Local(Type(), "created-at", DateTime.SpecifyKind(local.ToUniversalTime(), DateTimeKind.Unspecified)));
        Assert.Equal(new DateTime(2026, 3, 3), RecordFields.Local(Type(), "due-date", new DateTime(2026, 3, 3)));
    }

    [Fact]
    public void Today_is_the_day_of_the_read()
    {
        var (sql, parameters) = Read("""{ "due-date": { "lt": "$today" } }""");
        Assert.Equal(" WHERE [due-date] < @p0", sql);
        Assert.Equal(DateTime.Today, Convert.ToDateTime(Assert.Single(parameters), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(" WHERE [due-date] = @p0", Read("""{ "due-date": "$today" }""").Sql);
        Assert.Equal(DateTime.Today.AddDays(-180), Convert.ToDateTime(Read("""{ "due-date": { "gte": "$today-180d" } }""").Parameters.Single(), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("$userEmployee", "[assigned-to] IN (SELECT u.[EmployeeId] FROM [AspNetUsers] u WHERE u.[UserName] = @p0 AND u.[EmployeeId] IS NOT NULL)")]
    [InlineData("$userId", "[assigned-to] IN (SELECT u.[Id] FROM [AspNetUsers] u WHERE u.[UserName] = @p0 AND u.[Id] IS NOT NULL)")]
    [InlineData("$userDepartment", "[assigned-to] IN (SELECT e.[DepartmentId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = @p0)")]
    public void A_user_word_is_resolved_in_the_read_and_no_user_reads_no_row(string word, string condition)
    {
        var (sql, parameters) = Read($$"""{ "assigned-to": "{{word}}" }""");
        Assert.Equal(" WHERE " + condition, sql);
        Assert.Equal(new object?[] { "sara" }, parameters);
        Assert.Equal(" WHERE 1 = 0", Read($$"""{ "assigned-to": "{{word}}" }""", user: null).Sql);
    }

    [Fact]
    public void An_or_group_holds_two_to_ten_wheres_one_of_which_may_be_a_membership()
    {
        var (sql, parameters) = Read("""
            { "title": "x", "$or": [ { "sprint": null }, { "exists": { "model": "wq.member", "match": { "work-space": "work-space" }, "employee": "employee", "where": { "is-active": true } } } ] }
            """);
        Assert.Equal(" WHERE [title] = @p0 AND (([sprint] IS NULL) OR (EXISTS (SELECT 1 FROM [wq].[member] w_m WHERE w_m.[work-space] = [wq].[item].[work-space] "
            + "AND w_m.[employee] IN (SELECT w_u.[EmployeeId] FROM [AspNetUsers] w_u WHERE w_u.[UserName] = @p1 AND w_u.[EmployeeId] IS NOT NULL) AND w_m.[is-active] = @p2)))", sql);
        Assert.Equal(new object?[] { "x", "sara", true }, parameters);
    }

    [Fact]
    public void notExists_without_a_user_column_is_a_plain_anti_join()
    {
        var (sql, parameters) = Read("""{ "notExists": { "model": "wq.submission", "match": { "item": "id" } } }""", user: null);
        Assert.Equal(" WHERE NOT EXISTS (SELECT 1 FROM [wq].[submission] w_m WHERE w_m.[item] = [wq].[item].[id])", sql);
        Assert.Empty(parameters);
        // a membership that names a user column while there is no user matches nobody
        Assert.Equal(" WHERE 1 = 0", Read("""{ "exists": { "model": "wq.member", "match": { "work-space": "work-space" }, "user": "user-name" } }""", user: null).Sql);
        // one that is not set up (the own field is unknown) keeps no row
        Assert.Equal(" WHERE 1 = 0", Read("""{ "exists": { "model": "wq.member", "match": { "work-space": "nope" } } }""").Sql);
    }

    /// <summary>SCRUM-1133: the row that must exist may be asked for the reader too.</summary>
    [Fact]
    public void The_where_of_an_exists_takes_the_user_words()
    {
        const string Where = """{ "exists": { "model": "wq.member", "match": { "work-space": "work-space" }, "where": { "discipline": "$userDisciplines" } } }""";
        var (sql, parameters) = Read(Where);
        Assert.Equal(" WHERE EXISTS (SELECT 1 FROM [wq].[member] w_m WHERE w_m.[work-space] = [wq].[item].[work-space] AND w_m.[discipline] IN "
            + "(SELECT e.[DisciplineId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = @p0))", sql);
        Assert.Equal(new object?[] { "sara" }, parameters);
        Assert.Contains("AND 1 = 0", Read(Where, user: null).Sql);   // without a user nothing fits
    }

    [Fact]
    public void A_path_filters_by_a_field_of_the_row_a_lookup_points_to()
    {
        var targets = new Dictionary<string, RecordModel> { ["work-space"] = ModelRecords.Parse("wq", "space", Space) };
        var (sql, parameters) = Read("""{ "work-space.owner-department": "$userDepartment", "work-space.key": { "ne": "OLD" } }""", setup: f => f.Targets = targets);
        Assert.Equal(" WHERE [work-space] IN (SELECT [id] FROM [wq].[space] WHERE [owner-department] IN (SELECT e.[DepartmentId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = @p0))"
            + " AND [work-space] IN (SELECT [id] FROM [wq].[space] WHERE ([key] IS NULL OR LOWER([key]) <> LOWER(@p1)))", sql);
        Assert.Equal(new object?[] { "sara", "OLD" }, parameters);
        // a path whose lookup has no target model in the read is refused, never ignored
        Assert.Throws<PEMS.Application.Grids.GridQueryException>(() => Read("""{ "work-space.key": "A" }"""));
        Assert.Throws<PEMS.Application.Grids.GridQueryException>(() => Read("""{ "title.key": "A" }""", setup: f => f.Targets = targets));
    }

    [Fact]
    public void An_unknown_field_is_refused()
        => Assert.Throws<PEMS.Application.Grids.GridQueryException>(() => Read("""{ "nope": 1 }"""));

    private static async Task<(string Sql, List<object?> Parameters)> Bound(string where, Dictionary<string, string?> request)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var parameters = new List<object?>();
        var filter = new RecordFilter(Type(), parameters);
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, Type(), JsonNode.Parse(where)!.AsObject(), request.GetValueOrDefault, CancellationToken.None), "sara");
        return (filter.Sql, parameters);
    }

    [Fact]
    public async Task The_rows_a_record_links_are_not_given_when_nobody_may_open_that_record()
    {
        const string where = """{ "id": { "linkedFrom": { "model": "wq.item", "field": "related", "id": "param:id", "mayRead": true } } }""";
        Assert.Equal(" WHERE 1 = 0", (await Bound(where, new() { ["id"] = "7" })).Sql);
    }

    [Fact]
    public async Task A_parameter_is_bound_from_the_request_a_missing_optional_one_drops_its_condition_a_missing_required_one_reads_no_row()
    {
        const string where = """{ "work-space": "param:id", "sprint": "param:sprintId?" }""";
        var (sql, parameters) = await Bound(where, new() { ["id"] = "7", ["sprintId"] = "3" });
        Assert.Equal(" WHERE [work-space] = @p0 AND [sprint] = @p1", sql);
        Assert.Equal(new object?[] { 7, 3 }, parameters);
        Assert.Equal(" WHERE [work-space] = @p0", (await Bound(where, new() { ["id"] = "7" })).Sql);
        Assert.Equal(" WHERE [work-space] = @p0", (await Bound(where, new() { ["id"] = "7", ["sprintId"] = " " })).Sql);
        Assert.Equal(" WHERE 1 = 0", (await Bound(where, new() { ["sprintId"] = "3" })).Sql);
        // a where without parameters is given back as it is
        Assert.Equal(" WHERE [sprint] IS NULL", (await Bound("""{ "sprint": null }""", new())).Sql);
    }

    /// <summary>SCRUM-1350: "lookup.exists": the items of every space that has the department of one space (the versions of one family, the lines of one group).</summary>
    [Fact]
    public void An_existence_may_be_asked_of_the_row_a_lookup_points_to()
    {
        var targets = new Dictionary<string, RecordModel> { ["work-space"] = ModelRecords.Parse("wq", "space", Space) };
        const string Same = """{ "model": "wq.space", "match": { "owner-department": "owner-department" }, "where": { "id": 7 } }""";
        const string Asked = "EXISTS (SELECT 1 FROM [wq].[space] w_m WHERE w_m.[owner-department] = [wq].[space].[owner-department] AND w_m.[id] = @p0)";
        Assert.Equal($" WHERE [work-space] IN (SELECT [id] FROM [wq].[space] WHERE {Asked})", Read($$"""{ "work-space.exists": {{Same}} }""", setup: f => f.Targets = targets).Sql);
        Assert.Equal($" WHERE [work-space] IN (SELECT [id] FROM [wq].[space] WHERE NOT {Asked})", Read($$"""{ "work-space.notExists": {{Same}} }""", setup: f => f.Targets = targets).Sql);
        Assert.Throws<PEMS.Application.Grids.GridQueryException>(() => Read($$"""{ "sprint.exists": {{Same}} }""", setup: f => f.Targets = targets));   // no lookup to a model
    }

    public static TheoryData<string, bool> Shapes => new()
    {
        { """{ "title": "x", "sprint": null, "due-date": { "lt": "$today" }, "assigned-to": "$userEmployee", "work-space": "param:id" }""", true },
        { """{ "$or": [ { "sprint": null }, { "sprint": "param:s" } ] }""", true },
        { """{ "$or": [ { "sprint": null } ] }""", false },                                                    // one group is no choice
        { """{ "$or": [ { "sprint": null }, { "$or": [ { "title": "a" }, { "title": "b" } ] } ] }""", false },   // no $or inside $or
        { """{ "exists": { "model": "wq.member", "match": { "work-space": "work-space" }, "employee": "employee" } }""", true },
        { """{ "notExists": { "entity": "Employee", "match": { "EmployeeId": "assigned-to" }, "where": { "IsActive": true } } }""", true },
        { """{ "exists": { "model": "member", "match": { "work-space": "work-space" } } }""", false },            // not a model address
        { """{ "exists": { "model": "wq.member" } }""", false },                                                  // no match
        { """{ "exists": { "model": "wq.member", "match": { "a": "b" }, "user": "u", "employee": "e" } }""", false },
        { """{ "work-space.owner-department": 5 }""", true },
        { """{ "work-space.exists": { "model": "wq.space", "match": { "owner-department": "owner-department" }, "where": { "id": "param:id" } } }""", true },   // asked of the row the lookup points to
        { """{ "work-space.notExists": { "model": "wq.space" } }""", false },
        { """{ "work-space.space.exists": { "model": "wq.space", "match": { "key": "key" } } }""", false },
        { """{ "work-space.owner.department": 5 }""", false },                                                   // one level only
        { """{ "id": { "linkedFrom": { "model": "wq.item", "field": "related", "id": "param:id" } } }""", true },
        { """{ "id": { "linkedFrom": { "model": "wq.item", "field": "related", "id": { "match": { "code": "param:code" } } } } }""", true },
        { """{ "id": { "linkedFrom": { "model": "wq.item", "id": 1 } } }""", false },
        { """{ "id": { "linkedFrom": { "model": "wq.item", "field": "related", "id": "param:id", "mayRead": true } } }""", true },
        { """{ "id": { "linkedFrom": { "model": "wq.item", "field": "related", "id": { "match": { "code": "a" } }, "mayRead": true } } }""", false },
        { """{ "title": { "like": "x" } }""", false },
        { """{ "title": ["a"] }""", false },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_shape_of_a_where_is_checked_with_the_definition(string where, bool valid) => Assert.Equal(valid, RecordFilter.IsWhere(JsonNode.Parse(where)));

    [Fact]
    public void The_start_check_reads_the_own_fields_of_a_where()
    {
        var where = JsonNode.Parse("""
            { "title": "x", "work-space.key": "A", "$or": [ { "sprint": null }, { "due-date": "$today" } ], "exists": { "model": "wq.member", "match": { "work-space": "department" } } }
            """)!.AsObject();
        Assert.Equal(new[] { "title", "work-space", "sprint", "due-date", "department" }, RecordWhere.FieldNames(where));
        var types = new Dictionary<string, RecordModel> { ["wq.item"] = Type() };
        Assert.Empty(RecordSchemaApplier.Usage("data-source x", new JsonObject { ["model"] = "wq.item", ["fields"] = new JsonArray("title"), ["where"] = where.DeepClone() }, types));
        Assert.Contains(RecordSchemaApplier.Usage("data-source x", new JsonObject { ["model"] = "wq.item", ["where"] = JsonNode.Parse("""{ "$or": [ { "nope": 1 }, { "title": "a" } ] }""") }, types),
            p => p.Contains("'nope' is not a field", StringComparison.Ordinal));
    }

    [Fact]
    public void The_grid_definition_refuses_a_where_of_the_wrong_shape()
    {
        var grid = new RecordGridProvider(null!);
        JsonObject Parameters(string where) => new() { ["model"] = "wq.item", ["fields"] = new JsonArray("title"), ["where"] = JsonNode.Parse(where) };
        Assert.Empty(grid.ValidateParameters(Parameters("""{ "work-space": "param:id", "$or": [ { "sprint": null }, { "sprint": "param:s" } ] }""")));
        Assert.Contains(grid.ValidateParameters(Parameters("""{ "$or": [ { "sprint": null } ] }""")), e => e.Pointer == "/where");
    }
}
