using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A2 of SCRUM-1250): row access by membership (<c>exists</c> on a member model, with the optional <c>where</c> E2 IB3's rank gate uses) and by the user's discipline
/// (<c>$userDisciplines</c>), built by the same filter builder; the SQL text and its parameters are pure. Synthetic data only.
/// </summary>
public sealed class RowAccessMembershipTests
{
    private const string Letter = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "owner", "type": "user", "title": { "fa": "مالک", "en": "Owner" } },
            { "slug": "discipline", "type": "number", "title": { "fa": "رشته", "en": "Discipline" } },
            { "slug": "confidential", "type": "bool", "title": { "fa": "محرمانه", "en": "Confidential" } } ],
          "rowAccess": { "default": "none", "rules": [
            { "roles": ["Docs.Reader"], "where": { "confidential": false } },
            { "roles": ["Docs.Reader"], "where": { "exists": { "model": "docs.recipient", "match": { "letter": "id" }, "user": "user", "where": { "role": "Lead" } } } },
            { "roles": ["Docs.Engineer"], "where": { "discipline": "$userDisciplines" } },
            { "roles": ["Docs.Owner"], "where": { "owner": "$user", "subject": { "in": ["a", "b"] } } } ] } }
        """;

    private const string Recipient = """
        { "fields": [
            { "slug": "letter", "type": "lookup", "target": "docs.letter", "title": { "fa": "نامه", "en": "Letter" } },
            { "slug": "user", "type": "user", "title": { "fa": "کاربر", "en": "User" } },
            { "slug": "role", "type": "text", "maxLength": 20, "title": { "fa": "نقش", "en": "Role" } } ] }
        """;

    private static RecordModel Type(string payload = Letter) => ModelRecords.Parse("docs", "letter", payload);

    private static (string? Sql, List<object?> Values) Condition(string role, string? user, string payload = Letter)
    {
        var values = new List<object?>();
        var sql = RecordRowAccess.Condition(Type(payload), [role], user, v => { values.Add(v); return "@p" + (values.Count - 1).ToString(CultureInfo.InvariantCulture); });
        return (sql, values);
    }

    [Fact]
    public void exists_adds_an_EXISTS_on_the_member_model()
    {
        Assert.Empty(new ModelDefinitionKind().Validate(Letter, new DefinitionLimits()));
        var (sql, values) = Condition("Docs.Reader", "ali");
        Assert.Equal("(([confidential] = @p0) OR (EXISTS (SELECT 1 FROM [docs].[recipient] w_m WHERE w_m.[letter] = [docs].[letter].[id] AND w_m.[user] = @p1 AND w_m.[role] = @p2)))", sql);
        Assert.Equal([false, "ali", "Lead"], values);
    }

    [Fact]
    public void The_gate_builds_the_exists_with_where_through_RecordRowAccess()   // E2 IB3: the rank gate asks the same membership of the row's scope
    {
        var gate = System.Text.Json.Nodes.JsonNode.Parse("""{ "model": "docs.recipient", "match": { "letter": "id" }, "user": "user", "where": { "role": "Lead", "active": true } }""")!.AsObject();
        var values = new List<object?>();
        var sql = RecordRowAccess.ExistsCondition(Type(), gate, "ali", v => { values.Add(v); return "@g" + values.Count.ToString(CultureInfo.InvariantCulture); });
        Assert.Equal("EXISTS (SELECT 1 FROM [docs].[recipient] w_m WHERE w_m.[letter] = [docs].[letter].[id] AND w_m.[user] = @g1 AND w_m.[role] = @g2 AND w_m.[active] = @g3)", sql);
        Assert.Equal(["ali", "Lead", true], values);
    }

    [Fact]
    public void A_membership_and_an_expression_ask_a_utc_stamp_in_local_time()   // SCRUM-1499: one clock
    {
        var local = new DateTime(2026, 3, 3, 0, 30, 0, DateTimeKind.Local);
        var exists = System.Text.Json.Nodes.JsonNode.Parse("""
            { "model": "docs.recipient", "match": { "letter": "id" }, "where": { "created-at": { "gte": "2026-03-03T00:30:00" }, "role": "Lead" }, "expr": "row['updated-at'] < now()" }
            """)!.AsObject();
        var values = new List<object?>();
        var sql = WhereSql.Membership(Type(), exists, "ali", v => { values.Add(v); return "@g"; });
        Assert.Equal([local.ToUniversalTime(), "Lead"], values);
        Assert.Contains("w_m.[created-at] >= @g", sql);
        Assert.Contains(PEMS.Domain.Common.Clock.LocalSql("w_m.[updated-at]"), sql);
        Assert.Equal((PEMS.Domain.Common.Clock.LocalSql("[created-at]"), false), RecordFields.InExpression(Type(), "created-at"));
        Assert.Equal(("[confidential]", true), RecordFields.InExpression(Type(), "confidential"));
    }

    [Fact]
    public void userDisciplines_expands_to_an_in_list()
    {
        var (sql, values) = Condition("Docs.Engineer", "ali");
        Assert.Equal("(([discipline] IN (SELECT e.[DisciplineId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = @p0)))", sql);
        Assert.Equal(["ali"], values);
    }

    [Fact]
    public void A_user_without_an_employee_sees_no_row()   // no user at all: fail closed in SQL text; a user without an employee matches nothing in the subquery (heavy)
    {
        Assert.Equal("((1 = 0))", Condition("Docs.Engineer", null).Sql);
        Assert.Equal("(([confidential] = @p0) OR (1 = 0))", Condition("Docs.Reader", null).Sql);
    }

    [Fact]
    public void exists_naming_an_unknown_model_is_refused()
    {
        var bad = Letter.Replace("\"model\": \"docs.recipient\"", "\"model\": \"recipient\"", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(bad, new DefinitionLimits()), e => e.Pointer == "/rowAccess/rules/1/where/exists/model" && e.Code == "required");
        var wrongMatch = Letter.Replace("\"match\": { \"letter\": \"id\" }", "\"match\": { \"letter\": \"nothing\" }", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(wrongMatch, new DefinitionLimits()), e => e.Pointer == "/rowAccess/rules/1/where/exists/match/letter" && e.Code == "unknown-field");
        // a well-formed key of a model that is not there is a start problem
        Assert.Contains("'docs.recipient', which is not a model", Assert.Single(RecordRowAccess.Problems(Type(), new Dictionary<string, RecordModel>())), StringComparison.Ordinal);
        var types = new Dictionary<string, RecordModel> { ["docs.recipient"] = ModelRecords.Parse("docs", "recipient", Recipient.Replace("\"slug\": \"role\"", "\"slug\": \"duty\"", StringComparison.Ordinal)) };
        Assert.Contains("'role' is not a field of docs.recipient", Assert.Single(RecordRowAccess.Problems(Type(), types)), StringComparison.Ordinal);
        Assert.Empty(RecordRowAccess.Problems(Type(), new Dictionary<string, RecordModel> { ["docs.recipient"] = ModelRecords.Parse("docs", "recipient", Recipient) }));
    }

    [Fact]
    public void Old_tokens_give_the_same_sql()
    {
        var (sql, values) = Condition("Docs.Owner", "ali");
        Assert.Equal("(([owner] = @p0 AND [subject] IN (@p1, @p2)))", sql);
        Assert.Equal(["ali", "a", "b"], values);
    }
}
