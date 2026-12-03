using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1005 (ADR-0017): row access rules of a record type: the definition check, and the condition every read and write by id gets (the roles a rule is for, "$user", in lists, fail closed).</summary>
public sealed class RecordRowAccessTests
{
    private static string Payload(string rowAccess) => $$"""
        { "titleField": "title",
          "fields": [
            { "name": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "name": "level", "type": "text", "maxLength": 20, "title": { "fa": "سطح", "en": "Level" } },
            { "name": "owner", "type": "user", "title": { "fa": "مالک", "en": "Owner" } },
            { "name": "unitId", "type": "number", "title": { "fa": "واحد", "en": "Unit" } } ],
          "rowAccess": {{rowAccess}} }
        """;

    private const string Rules = """
        [ { "roles": ["Administrator"] },
          { "roles": ["RiskOfficer"], "where": { "level": { "in": ["public", "internal"] } } },
          { "roles": ["Staff"], "where": { "owner": "$user", "isActive": true } } ]
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string rowAccess) => new RecordTypeKind().Validate(Payload(rowAccess), new DefinitionLimits());

    private static (string? Sql, List<object?> Values) Condition(string[] roles, string? user, string rules = Rules)
    {
        var type = RecordTypeKind.Parse("risk-register", Payload(rules));
        var values = new List<object?>();
        var sql = RecordRowAccess.Condition(type, roles, user, v => { values.Add(v); return "@p" + (values.Count - 1); });
        return (sql, values);
    }

    [Fact]
    public void A_record_type_may_declare_rules_of_roles_and_conditions()
    {
        Assert.Empty(Validate(Rules));
        var type = RecordTypeKind.Parse("risk-register", Payload(Rules));
        Assert.Equal(3, type.RowAccess!.Count);
        Assert.Null(type.RowAccess[0].Where);
        Assert.Null(RecordTypeKind.Parse("risk-register", Payload("null")).RowAccess);
    }

    [Theory]
    [InlineData("[]", "/rowAccess")]
    [InlineData("{ \"roles\": [\"A\"] }", "/rowAccess")]
    [InlineData("[ { \"where\": { \"level\": \"public\" } } ]", "/rowAccess/0/roles")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"secret\": 1 } } ]", "/rowAccess/0/where/secret")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"unitId\": \"abc\" } } ]", "/rowAccess/0/where/unitId")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"level\": { \"in\": [] } } } ]", "/rowAccess/0/where/level")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"level\": { \"like\": \"p%\" } } } ]", "/rowAccess/0/where/level")]
    [InlineData("[ { \"roles\": [\"A\"], \"sql\": \"1=1\" } ]", "/rowAccess/0/sql")]
    public void A_bad_rule_is_refused_at_its_pointer(string rowAccess, string pointer)
        => Assert.Contains(Validate(rowAccess), e => e.Pointer == pointer);

    [Fact]
    public void Without_rules_and_for_a_rule_without_where_every_row_is_visible()
    {
        var plain = RecordTypeKind.Parse("risk-register", Payload("null"));
        Assert.Null(RecordRowAccess.Condition(plain, ["Staff"], "u1", _ => "@p"));
        Assert.Null(Condition(["administrator"], "u1").Sql);   // role names are compared without case
        Assert.Null(Condition(["Staff", "Administrator"], "u1").Sql);
    }

    [Fact]
    public void A_user_with_no_rule_sees_nothing()
        => Assert.Equal("1 = 0", Condition(["Guest"], "u1").Sql);

    [Fact]
    public void An_in_list_and_the_signed_in_user_become_parameters_and_rules_of_several_roles_are_joined_with_or()
    {
        var officer = Condition(["RiskOfficer"], "u1");
        Assert.Equal("(([level] IN (@p0, @p1)))", officer.Sql);
        Assert.Equal(new object?[] { "public", "internal" }, officer.Values);

        var both = Condition(["RiskOfficer", "Staff"], "u1");
        Assert.Equal("(([level] IN (@p0, @p1)) OR ([owner] = @p2 AND [IsActive] = @p3))", both.Sql);
        Assert.Equal("u1", both.Values[2]);
        Assert.Equal(true, both.Values[3]);
        Assert.DoesNotContain("u1", both.Sql!, StringComparison.Ordinal);   // values are never written into the SQL
    }

    [Fact]
    public void The_signed_in_user_of_no_user_matches_no_row()
        => Assert.Equal("((1 = 0 AND [IsActive] = @p0))", Condition(["Staff"], null).Sql);
}
