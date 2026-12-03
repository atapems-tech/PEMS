using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1000 (ADR-0017): the permission-set kind (the sample of the harness) and its refusals: names in the module's namespace, only declared permissions granted, both languages.</summary>
public sealed class PermissionSetTests
{
    private const string Sample = """
        { "module": "ToolLoans",
          "permissions": [
            { "name": "ToolLoans.View", "title": { "fa": "مشاهده امانت‌ها", "en": "View loans" } },
            { "name": "ToolLoans.Create", "title": { "fa": "ثبت امانت", "en": "Request a loan" } },
            { "name": "ToolLoans.Delete", "title": { "fa": "حذف امانت", "en": "Delete a loan" }, "destructive": true } ],
          "roles": [ { "name": "ToolLoans.StoreKeeper", "title": { "fa": "انباردار ابزار", "en": "Tool store keeper" } } ],
          "grants": [
            { "permission": "ToolLoans.View", "roles": ["ToolLoans.StoreKeeper", "Admin"] },
            { "permission": "ToolLoans.Delete", "roles": ["ToolLoans.StoreKeeper"] } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new PermissionSetKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void The_sample_is_valid() => Assert.Empty(Check(Sample));

    [Theory]
    [InlineData("""{ "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ] }""", "/module", "required")]
    [InlineData("""{ "module": "toolLoans", "permissions": [] }""", "/module", "required")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [] }""", "/permissions", "required")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "Users.Delete", "title": { "fa": "ا", "en": "A" } } ] }""", "/permissions/0/name", "invalid-name")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } }, { "name": "ToolLoans.view", "title": { "fa": "ا", "en": "A" } } ] }""", "/permissions/1/name", "duplicate")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "en": "A" } } ] }""", "/permissions/0/title", "missing-translation")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "roles": [ { "name": "Admin", "title": { "fa": "ا", "en": "A" } } ] }""", "/roles/0/name", "invalid-name")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "grants": [ { "permission": "Users.Delete", "roles": ["Admin"] } ] }""", "/grants/0/permission", "not-declared")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "grants": [ { "permission": "ToolLoans.View", "roles": [] } ] }""", "/grants/0/roles", "required")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "users": [] }""", "/users", "unknown-property")]
    public void A_wrong_permission_set_is_refused_with_a_pointer(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);
}
