using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1082: the parts of a record where that a folder list needs: groups that all hold, conditions chosen by a request value, the reader's department, work handed over, a tree below a row.</summary>
public sealed class WhereFoldersTests
{
    private const string Item = """
        { "fields": [
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "owner", "type": "number", "title": { "fa": "مالک", "en": "Owner" } },
            { "slug": "parent", "type": "number", "title": { "fa": "والد", "en": "Parent" } } ] }
        """;

    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    private static RecordModel Type() => ModelRecords.Parse("wf", "item", Item);

    private static Func<string, string?> Asked(params (string Name, string Value)[] values) => name => values.FirstOrDefault(v => v.Name == name).Value;

    private static (string Sql, List<object?> Parameters) Read(JsonObject where, string? user = "sara")
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(Type(), parameters);
        filter.Fixed(where, user);
        return (filter.Sql, parameters);
    }

    [Fact]
    public void Every_group_of_all_holds()
    {
        var where = J("""{ "title": "a", "$all": [ { "owner": 1 }, { "$or": [ { "parent": null }, { "parent": 2 } ] } ] }""");
        Assert.True(RecordFilter.IsWhere(where));
        Assert.Equal(["title", "owner", "parent", "parent"], RecordWhere.FieldNames(where));
        Assert.Equal(" WHERE [title] = @p0 AND ([owner] = @p1) AND (([parent] IS NULL) OR ([parent] = @p2))".Replace("AND ((", "AND (((") + ")", Read(where).Sql);
        Assert.False(RecordFilter.IsWhere(J("""{ "$all": [] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$all": [ { "$all": [ { "owner": 1 } ] } ] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$all": [ { "owner": "param:owner?" } ] }""")));   // a dropped condition may not drop the list
    }

    [Fact]
    public void Conditions_of_the_same_name_are_joined_and_none_replaces_another()
    {
        var where = J("""{ "owner": 1, "$when": [ { "param": "a", "where": { "owner": 2 } }, { "param": "b", "where": { "owner": "param:b" } }, { "param": "c", "where": { "title": "x" } } ] }""");
        Assert.True(RecordFilter.IsWhere(where));
        Assert.Equal("""{"owner":1}""", RecordWhereWhen.Apply(where, Asked())!.ToJsonString());
        Assert.Equal("""{"owner":1,"$all":[{"owner":2}]}""", RecordWhereWhen.Apply(where, Asked(("a", "true")))!.ToJsonString());
        Assert.Equal("""{"owner":1,"title":"x"}""", RecordWhereWhen.Apply(where, Asked(("c", "true")))!.ToJsonString());
    }

    [Theory]
    [InlineData("trash", false, true)]
    [InlineData("inbox", true, true)]
    [InlineData(null, true, false)]
    public void An_entry_may_ask_for_any_value_or_for_none_of_some_values(string? folder, bool notHolds, bool givenHolds)
    {
        var not = J("""{ "$when": [ { "param": "folder", "not": ["all", "Trash"], "where": { "owner": 1 } } ] }""");
        var given = J("""{ "$when": [ { "param": "folder", "given": true, "where": { "owner": 1 } } ] }""");
        Assert.True(RecordFilter.IsWhere(not));
        Assert.True(RecordFilter.IsWhere(given));
        var asked = folder is null ? Asked() : Asked(("folder", folder));
        Assert.Equal(notHolds, RecordWhereWhen.Apply(not, asked)!.ContainsKey("owner"));
        Assert.Equal(givenHolds, RecordWhereWhen.Apply(given, asked)!.ContainsKey("owner"));
        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "folder", "equals": "a", "given": true, "where": { "owner": 1 } } ] }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "$when": [ { "param": "folder", "not": [], "where": { "owner": 1 } } ] }""")));
    }

    [Fact]
    public void A_text_field_may_contain_the_asked_text()
    {
        var (sql, parameters) = Read(J("""{ "title": { "contains": "pump" } }"""));
        Assert.StartsWith(" WHERE [title] LIKE @p0", sql, StringComparison.Ordinal);
        Assert.Equal("%pump%", parameters.Single());
    }

    [Fact]
    public void A_member_may_name_the_readers_department()
    {
        var where = J("""{ "exists": { "model": "wf.share", "match": { "item": "id" }, "department": "unit" } }""");
        Assert.True(RecordFilter.IsWhere(where));
        var (sql, parameters) = Read(where);
        Assert.Contains("w_m.[unit] IN (SELECT w_e.[DepartmentId] FROM [Employees] w_e INNER JOIN [AspNetUsers] w_u", sql, StringComparison.Ordinal);
        Assert.Contains("sara", parameters);
        Assert.Contains("1 = 0", Read(where, null).Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Work_handed_over_is_the_givers_while_the_hand_over_is_in_force()
    {
        var where = J("""{ "exists": { "model": "wf.share", "match": { "item": "id" }, "employee": "person", "onBehalf": { "model": "wf.hand-over", "giver": "from-user", "taker": "to-user", "expr": "row.active == true" } } }""");
        Assert.True(RecordFilter.IsWhere(where));
        var sql = Read(where).Sql;
        Assert.Contains("w_u.[Id] IN (SELECT w_d.[from-user] FROM", sql, StringComparison.Ordinal);
        Assert.Contains("w_d.[to-user] IN (SELECT w_t.[Id] FROM [AspNetUsers] w_t WHERE w_t.[UserName] = @p", sql, StringComparison.Ordinal);
        Assert.Contains("w_d.[active]", sql, StringComparison.Ordinal);
        Assert.False(RecordFilter.IsWhere(J("""{ "exists": { "model": "wf.share", "match": { "item": "id" }, "onBehalf": { "model": "wf.hand-over", "giver": "a", "taker": "b" } } }""")));   // no user column
        Assert.False(RecordFilter.IsWhere(J("""{ "exists": { "model": "wf.share", "match": { "item": "id" }, "employee": "person", "onBehalf": { "model": "wf.hand-over", "giver": "a" } } }""")));
    }

    [Fact]
    public void A_member_may_be_a_row_of_a_tree_or_one_below_it()
    {
        var where = J("""{ "exists": { "model": "wf.share", "match": { "item": "id" }, "under": { "member": "label", "model": "wf.label", "parent": "parent", "owner": "owner", "id": "5" } } }""");
        Assert.True(RecordFilter.IsWhere(where));
        var (sql, parameters) = Read(where);
        Assert.Contains(5, parameters);
        Assert.Contains("w_m.[label] IN (SELECT w_t0.", sql, StringComparison.Ordinal);
        Assert.Contains("w_t3.[parent] IN (SELECT w_t2.", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("w_t4", sql, StringComparison.Ordinal);   // the row itself and three levels below it
        Assert.Contains("w_t0.[owner] IS NULL OR w_t0.[owner] IN (SELECT w_o.[Id]", sql, StringComparison.Ordinal);   // a private label of somebody else finds nothing
        Assert.Contains("1 = 0", Read(J("""{ "exists": { "model": "wf.share", "match": { "item": "id" }, "under": { "member": "label", "model": "wf.label", "parent": "parent", "id": "x" } } }""")).Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_first_rows_of_a_thread_are_listed_when_asked()
    {
        var roots = J("""{ "parent": "parent", "param": "view", "equals": "thread" }""");
        var parameters = new List<object?>();
        var filter = new RecordFilter(Type(), parameters);
        filter.Fixed(J("""{ "owner": 1 }"""), "sara");
        RecordRootsOnly.Apply(filter, Type(), roots, Asked(("view", "flat")));
        Assert.Equal(" WHERE [owner] = @p0", filter.Sql);
        RecordRootsOnly.Apply(filter, Type(), roots, Asked(("view", "thread")));
        Assert.Contains("([parent] IS NULL OR [parent] NOT IN (SELECT [id] FROM", filter.Sql, StringComparison.Ordinal);
        Assert.EndsWith(" WHERE [owner] = @p0))", filter.Sql, StringComparison.Ordinal);

        var errors = new List<DefinitionFieldError>();
        RecordRootsOnly.Validate(roots, ["parent"], errors);
        Assert.Empty(errors);
        RecordRootsOnly.Validate(J("""{ "parent": "nope", "more": 1 }"""), ["parent"], errors);
        Assert.Equal(["/rootsOnly/more", "/rootsOnly/param", "/rootsOnly/parent"], errors.Select(e => e.Pointer).Order(StringComparer.Ordinal));
    }
}
