using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1080: the generic inputs the letter side models needed: rules on delete, a count over the rows below a row, a count of different values, link lists with a target, a save key with a condition,
/// a label that follows one key of the target, and reminders at a time of the row.
/// </summary>
public sealed class SideModelInputsTests
{
    private const string Item = """
        { "fields": [
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "parent", "type": "lookup", "target": "wq.item", "title": { "fa": "والد", "en": "Parent" } },
            { "slug": "letter", "type": "number", "title": { "fa": "نامه", "en": "Letter" } },
            { "slug": "due-at", "type": "datetime", "title": { "fa": "موعد", "en": "Due" } },
            { "slug": "sent-at", "type": "datetime", "title": { "fa": "ارسال", "en": "Sent" } } ] }
        """;

    private static RecordType Type() => ModelRecords.Parse("wq", "item", Item);

    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static List<DefinitionFieldError> Rules(string rules)
    {
        var errors = new List<DefinitionFieldError>();
        RecordRules.Validate(JsonNode.Parse(rules), Type(), errors);
        return errors;
    }

    [Fact]
    public void A_rule_may_be_for_the_delete()
    {
        Assert.Empty(Rules("""[ { "on": "delete", "when": "counts.n > 0", "counts": { "n": { "recordType": "wq.item", "parent": "parent" } }, "message": { "fa": "زیرمجموعه دارد.", "en": "It has rows below." } } ]"""));
        Assert.NotEmpty(Rules("""[ { "on": "archive", "when": "values.title == 'x'", "message": { "fa": "بایگانی", "en": "Archive" } } ]"""));
    }

    [Fact]
    public void A_count_may_total_the_rows_below_and_count_different_values()
    {
        var count = Obj("""{ "name": "n", "recordType": "wq.item", "parent": "parent", "field": "letter", "distinct": true, "tree": "parent" }""");
        Assert.True(RecordReadColumns.Distinct(count));
        var parameters = new List<object?>();
        var sql = RecordReadColumns.CountSql(Type(), count, [3, 5], [], "sara", parameters, own: Type());
        Assert.StartsWith("WITH [n] AS (", sql, StringComparison.Ordinal);
        Assert.Contains("UNION ALL", sql, StringComparison.Ordinal);
        Assert.Contains("COUNT(DISTINCT x.[v])", sql, StringComparison.Ordinal);
        Assert.Equal(sql.Split("@p").Length - 1, parameters.Count);   // every parameter is used once, in order
        Assert.Contains(3, parameters);
        Assert.Contains(5, parameters);

        // without tree: the different values per row, no walk
        count.Remove("tree");
        Assert.Contains("COUNT(DISTINCT ", RecordReadColumns.CountSql(Type(), count, [3], [], null, []), StringComparison.Ordinal);
        Assert.DoesNotContain("WITH", RecordReadColumns.CountSql(Type(), count, [3], [], null, []), StringComparison.Ordinal);

        IReadOnlyList<DefinitionFieldError> Checked(string c) => new RecordGridProvider(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.item", "fields": ["title"], "counts": [ {{c}} ] }"""));
        Assert.Empty(Checked("""{ "name": "n", "recordType": "wq.item", "parent": "parent", "field": "letter", "distinct": true, "tree": "parent" }"""));
        Assert.Contains(Checked("""{ "name": "n", "recordType": "wq.item", "parent": "parent", "distinct": true }"""), e => e.Pointer.EndsWith("/distinct", StringComparison.Ordinal));
        Assert.Contains(Checked("""{ "name": "n", "recordType": "wq.item", "parent": "parent", "measure": "sum", "field": "letter", "tree": "parent" }"""), e => e.Pointer.EndsWith("/tree", StringComparison.Ordinal));
    }

    [Fact]
    public void A_link_list_with_a_target_shows_the_names_and_keeps_its_maximum()
    {
        var links = AdoptedLinks.Parse(JsonNode.Parse("""{ "links": "Member", "key": "GroupId", "value": "PersonId", "target": "shop.person", "targetLabel": "name", "max": 2 }"""));
        Assert.NotNull(links);
        Assert.Equal(("shop.person", "name", 2), (links.Target, links.TargetLabel, links.Max));
        var rows = new List<Dictionary<string, object?>> { new() { ["people"] = "4,2,9" }, new() { ["people"] = null } };
        RecordLinkTargets.Fill(links, "people", "names", rows, new Dictionary<int, string?> { [2] = "Ana", [4] = "Ben" });
        Assert.Equal("#9, Ana, Ben", rows[0]["names"]);
        Assert.Null(rows[1]["names"]);
    }

    [Fact]
    public void A_save_key_may_look_among_the_rows_that_hold_other_values_only()
    {
        var plain = RecordUpserts.FindSql(Type(), ["title"], new Dictionary<string, object?> { ["title"] = "x" });
        var active = RecordUpserts.FindSql(Type(), ["title"], new Dictionary<string, object?> { ["title"] = "x" }, Obj("""{ "is-active": true }"""));
        Assert.DoesNotContain("active", plain.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("active", active.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(plain.Parameters.Count + 1, active.Parameters.Count);
    }

    [Theory]
    [InlineData("employee-id.position", true)]
    [InlineData("EmployeeId.Position", false)]
    [InlineData("employee-id.unit.name", false)]
    [InlineData("employee-id.", false)]
    public void A_label_may_follow_one_key_of_the_target(string name, bool path)
    {
        Assert.Equal(path, RecordLookups.IsPath(name));
        Assert.Equal("{full-name}", RecordLookups.WithoutPaths("{full-name} {employee-id.position}").Trim());
    }

    [Fact]
    public void A_notification_may_go_to_the_user_a_field_names()
        => Assert.Equal([7], RecordNotify.UserIds(Obj("""{ "to": [ { "user": "owner" }, { "user": "nobody" }, { "roles": ["A"] } ] }"""), new Dictionary<string, object?> { ["owner"] = 7, ["nobody"] = null }));

    [Fact]
    public void A_timed_reminder_names_its_time_and_its_stamp()
    {
        List<DefinitionFieldError> Checked(string more)
        {
            var errors = new List<DefinitionFieldError>();
            RecordReminders.Validate(JsonNode.Parse($$"""[ { "name": "due", "when": "true", "to": ["letter"], "title": "Due", "message": "{title}", "url": "/x/{letter}" {{more}} } ]"""), Type(), errors);
            return errors;
        }
        var ok = Checked(""", "at": "due-at", "stamp": "sent-at" """);
        Assert.True(ok.Count == 0, string.Join(" | ", ok.Select(e => e.Pointer + ": " + e.Message)));
        Assert.NotEmpty(Checked(""", "at": "due-at" """));
        Assert.NotEmpty(Checked(""", "at": "title", "stamp": "sent-at" """));
    }
}
