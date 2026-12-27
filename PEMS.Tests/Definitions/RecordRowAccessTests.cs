using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1005 (ADR-0017): row access rules of a record type: the definition check, and the condition every read and write by id gets (the roles a rule is for, "$user", in lists, fail closed).</summary>
public sealed class RecordRowAccessTests
{
    private static string Payload(string rowAccess) => $$"""
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "level", "type": "text", "maxLength": 20, "title": { "fa": "سطح", "en": "Level" } },
            { "slug": "owner", "type": "user", "title": { "fa": "مالک", "en": "Owner" } },
            { "slug": "unit-id", "type": "number", "title": { "fa": "واحد", "en": "Unit" } } ],
          "rowAccess": {{rowAccess}} }
        """;

    private const string Rules = """
        [ { "roles": ["Administrator"] },
          { "roles": ["RiskOfficer"], "where": { "level": { "in": ["public", "internal"] } } },
          { "roles": ["Staff"], "where": { "owner": "$user", "is-active": true } } ]
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string rowAccess) => new ModelDefinitionKind().Validate(Payload(rowAccess), new DefinitionLimits());

    private static (string? Sql, List<object?> Values) Condition(string[] roles, string? user, string rules = Rules)
    {
        var type = ModelRecords.Parse("risk", "register", Payload(rules));
        var values = new List<object?>();
        var sql = RecordRowAccess.Condition(type, roles, user, v => { values.Add(v); return "@p" + (values.Count - 1); });
        return (sql, values);
    }

    [Fact]
    public void A_record_type_may_declare_rules_of_roles_and_conditions()
    {
        Assert.Empty(Validate(Rules));
        var type = ModelRecords.Parse("risk", "register", Payload(Rules));
        Assert.Equal(3, type.RowAccess!.Count);
        Assert.Null(type.RowAccess[0].Where);
        Assert.Null(ModelRecords.Parse("risk", "register", Payload("null")).RowAccess);
    }

    [Theory]
    [InlineData("[]", "/rowAccess")]
    [InlineData("{ \"roles\": [\"A\"] }", "/rowAccess/rules")]   // SCRUM-1032: an object is the { default, rules } form
    [InlineData("[ { \"where\": { \"level\": \"public\" } } ]", "/rowAccess/0/roles")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"secret\": 1 } } ]", "/rowAccess/0/where/secret")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"unit-id\": \"abc\" } } ]", "/rowAccess/0/where/unit-id")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"level\": { \"in\": [] } } } ]", "/rowAccess/0/where/level")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"level\": { \"like\": \"p%\" } } } ]", "/rowAccess/0/where/level")]
    [InlineData("[ { \"roles\": [\"A\"], \"sql\": \"1=1\" } ]", "/rowAccess/0/sql")]
    public void A_bad_rule_is_refused_at_its_pointer(string rowAccess, string pointer)
        => Assert.Contains(Validate(rowAccess), e => e.Pointer == pointer);

    [Fact]
    public void Without_rules_and_for_a_rule_without_where_every_row_is_visible()
    {
        var plain = ModelRecords.Parse("risk", "register", Payload("null"));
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
        Assert.Equal("(([level] IN (@p0, @p1)) OR ([owner] = @p2 AND [is-active] = @p3))", both.Sql);
        Assert.Equal("u1", both.Values[2]);
        Assert.Equal(true, both.Values[3]);
        Assert.DoesNotContain("u1", both.Sql!, StringComparison.Ordinal);   // values are never written into the SQL
    }

    [Fact]
    public void The_signed_in_user_of_no_user_matches_no_row()
        => Assert.Equal("((1 = 0 AND [is-active] = @p0))", Condition(["Staff"], null).Sql);

    // SCRUM-1032: the own unit and the open default.
    private const string UnitRules = """
        { "default": "all",
          "rules": [ { "roles": ["UnitUser"], "where": { "unit-id": "$userDepartment" } }, { "roles": ["Auditor"], "where": { "level": "public" } } ] }
        """;

    [Fact]
    public void The_object_form_with_a_default_and_the_own_unit_is_accepted()
    {
        Assert.Empty(Validate(UnitRules));
        var type = ModelRecords.Parse("risk", "register", Payload(UnitRules));
        Assert.Equal(2, type.RowAccess!.Count);
        Assert.True(type.RowAccessDefaultAll);
        Assert.False(ModelRecords.Parse("risk", "register", Payload(Rules)).RowAccessDefaultAll);
    }

    [Theory]
    [InlineData("{ \"default\": \"some\", \"rules\": [ { \"roles\": [\"A\"] } ] }", "/rowAccess/default")]
    [InlineData("{ \"default\": \"all\" }", "/rowAccess/rules")]
    [InlineData("{ \"rules\": [ { \"roles\": [\"A\"] } ], \"sql\": \"1=1\" }", "/rowAccess/sql")]
    [InlineData("{ \"rules\": [ { \"where\": { \"level\": \"public\" } } ] }", "/rowAccess/rules/0/roles")]
    [InlineData("[ { \"roles\": [\"A\"], \"where\": { \"level\": \"$userDepartment\" } } ]", "/rowAccess/0/where/level")]
    public void A_bad_object_form_or_own_unit_on_a_text_field_is_refused(string rowAccess, string pointer)
        => Assert.Contains(Validate(rowAccess), e => e.Pointer == pointer);

    [Fact]
    public void The_own_unit_is_the_department_of_the_users_employee_and_no_user_sees_nothing()
    {
        var unit = Condition(["UnitUser"], "u1", UnitRules);
        Assert.Equal("(([unit-id] IN (SELECT e.[DepartmentId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = @p0)))", unit.Sql);
        Assert.Equal(new object?[] { "u1" }, unit.Values);
        Assert.Equal("((1 = 0))", Condition(["UnitUser"], null, UnitRules).Sql);
    }

    [Fact]
    public void Default_all_opens_every_row_to_a_role_no_rule_names_and_default_none_keeps_it_out()
    {
        Assert.Null(Condition(["Guest"], "u1", UnitRules).Sql);
        Assert.Equal("1 = 0", Condition(["Guest"], "u1", UnitRules.Replace("\"all\"", "\"none\"")).Sql);
        Assert.Equal("(([level] = @p0))", Condition(["Auditor"], "u1", UnitRules).Sql);
    }
}
