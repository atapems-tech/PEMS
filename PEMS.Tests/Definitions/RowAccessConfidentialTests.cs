using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1324 (G-RA, G-DL of the fast wave W2-D): row access for rows confidential to their author, approvers, recipients and referral targets (a rule for the holders of a permission or
/// for every signed-in user, "$userId", "$userEmployee", notIn, a membership in a platform entity's table), and a function that answers a file run by GET. The SQL text is pure. Synthetic data.
/// </summary>
public sealed class RowAccessConfidentialTests
{
    private const string Note = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "registered-by", "type": "number", "title": { "fa": "ثبت‌کننده", "en": "Registered by" } },
            { "slug": "status", "type": "text", "maxLength": 40, "title": { "fa": "وضعیت", "en": "Status" } } ],
          "rowAccess": { "default": "none", "rules": [
            { "roles": ["SystemAdmin"] },
            { "permission": "Correspondence.Approve" },
            { "everyone": true, "where": { "registered-by": "$userId" } },
            { "everyone": true, "where": { "status": { "notIn": ["Draft", "Rejected"] }, "exists": { "entity": "LetterReferral", "match": { "LetterId": "id" }, "employee": "ReferredToEmployeeId" } } } ] } }
        """;

    private static RecordModel Type(string payload = Note) => ModelRecords.Parse("corr", "letter", payload);

    private static (string? Sql, List<object?> Values) Condition(RecordModel type, string role, string? user)
    {
        var values = new List<object?>();
        var sql = RecordRowAccess.Condition(type, [role], user, v => { values.Add(v); return "@p" + (values.Count - 1).ToString(CultureInfo.InvariantCulture); });
        return (sql, values);
    }

    private static RecordModel Bound(IEnumerable<string> held, bool withEntity)
        => Type() with
        {
            RowBound = new RowAccessBound(new HashSet<string>(held, StringComparer.Ordinal), withEntity
                ? new Dictionary<string, AdoptedTable?> { ["LetterReferral"] = new AdoptedTable("[dbo].[LetterReferrals]", new Dictionary<string, string> { ["LetterId"] = "[LetterId]", ["ReferredToEmployeeId"] = "[ReferredToEmployeeId]" }) }
                : new Dictionary<string, AdoptedTable?>())
        };

    [Fact]
    public void The_confidential_shape_passes_the_definition_check()
    {
        Assert.Empty(new ModelDefinitionKind().Validate(Note, new DefinitionLimits()));
        var rules = Type().RowAccess!;
        Assert.Equal(("Correspondence.Approve", false, true), (rules[1].Permission, rules[1].Everyone, rules[2].Everyone));
    }

    [Theory]
    [InlineData("{ \"roles\": [\"SystemAdmin\"], \"permission\": \"Correspondence.Approve\" }", "/rowAccess/rules/0", "wrong-type")]
    [InlineData("{ \"permission\": \"approve\" }", "/rowAccess/rules/0/permission", "wrong-type")]
    [InlineData("{ \"everyone\": false }", "/rowAccess/rules/0/everyone", "wrong-type")]
    [InlineData("{ \"everyone\": true, \"where\": { \"subject\": \"$userId\" } }", "/rowAccess/rules/0/where/subject", "wrong-type")]
    [InlineData("{ \"everyone\": true, \"where\": { \"status\": { \"notIn\": [] } } }", "/rowAccess/rules/0/where/status", "wrong-type")]
    [InlineData("{ \"everyone\": true, \"where\": { \"status\": { \"null\": \"no\" } } }", "/rowAccess/rules/0/where/status", "wrong-type")]
    [InlineData("{ \"everyone\": true, \"where\": { \"exists\": { \"entity\": \"LetterReferral\", \"match\": { \"LetterId\": \"id\" } } } }", "/rowAccess/rules/0/where/exists/user", "required")]
    [InlineData("{ \"everyone\": true, \"where\": { \"exists\": { \"entity\": \"Letter-Referral\", \"match\": { \"LetterId\": \"id\" }, \"employee\": \"ReferredToEmployeeId\" } } }", "/rowAccess/rules/0/where/exists/entity", "required")]
    public void A_wrong_rule_is_refused(string rule, string pointer, string code)
    {
        var payload = Note[..Note.IndexOf("\"rowAccess\"", StringComparison.Ordinal)] + "\"rowAccess\": { \"default\": \"none\", \"rules\": [ " + rule + " ] } }";
        Assert.Contains(new ModelDefinitionKind().Validate(payload, new DefinitionLimits()), e => e.Pointer == pointer && e.Code == code);
    }

    [Theory]   // SCRUM-1374
    [InlineData("false", "(([status] IS NOT NULL))")]
    [InlineData("true", "(([status] IS NULL))")]
    public void A_rule_may_ask_that_a_field_is_empty_or_not(string empty, string expected)
    {
        var payload = Note[..Note.IndexOf("\"rowAccess\"", StringComparison.Ordinal)] + "\"rowAccess\": { \"default\": \"none\", \"rules\": [ { \"everyone\": true, \"where\": { \"status\": { \"null\": " + empty + " } } } ] } }";
        Assert.Empty(new ModelDefinitionKind().Validate(payload, new DefinitionLimits()));
        var (sql, values) = Condition(Type(payload), "Clerk", "ali");
        Assert.Equal(expected, sql);
        Assert.Empty(values);
    }

    [Fact]
    public void An_unbound_type_lets_no_permission_holder_and_no_entity_membership_through()   // fail closed on a path that does not bind
    {
        var (sql, values) = Condition(Type(), "Clerk", "ali");
        Assert.Equal("(([registered-by] IN (SELECT u.[Id] FROM [AspNetUsers] u WHERE u.[UserName] = @p0 AND u.[Id] IS NOT NULL)) OR (([status] IS NULL OR [status] NOT IN (@p1, @p2)) AND 1 = 0))", sql);
        Assert.Equal(["ali", "Draft", "Rejected"], values);
    }

    [Fact]
    public void A_bound_reader_who_holds_the_permission_sees_every_row()
    {
        Assert.Null(Condition(Bound(["Correspondence.Approve"], withEntity: false), "Clerk", "ali").Sql);
        Assert.Null(Condition(Type(), "SystemAdmin", "ali").Sql);
        Assert.NotNull(Condition(Bound([], withEntity: false), "Clerk", "ali").Sql);
    }

    [Fact]
    public void A_bound_entity_membership_compares_the_readers_employee()
    {
        var (sql, values) = Condition(Bound([], withEntity: true), "Clerk", "ali");
        Assert.Equal("(([registered-by] IN (SELECT u.[Id] FROM [AspNetUsers] u WHERE u.[UserName] = @p0 AND u.[Id] IS NOT NULL)) OR (([status] IS NULL OR [status] NOT IN (@p1, @p2)) AND "
            + "EXISTS (SELECT 1 FROM [dbo].[LetterReferrals] w_m WHERE w_m.[LetterId] = [corr].[letter].[id] AND w_m.[ReferredToEmployeeId] IN (SELECT w_u.[EmployeeId] FROM [AspNetUsers] w_u WHERE w_u.[UserName] = @p3 AND w_u.[EmployeeId] IS NOT NULL))))", sql);
        Assert.Equal(["ali", "Draft", "Rejected", "ali"], values);
    }

    [Fact]
    public void No_user_sees_no_row_of_the_everyone_rules()
        => Assert.Equal("((1 = 0) OR (([status] IS NULL OR [status] NOT IN (@p0, @p1)) AND 1 = 0))", Condition(Bound([], withEntity: true), "Clerk", null).Sql);
}
