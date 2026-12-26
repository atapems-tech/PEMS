using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3): "roles": ["SystemAdmin"] on a data source or an action, beside "permission": only a user in one of the roles may read or run it. Both must hold when both are
// written. It is for a part that no permission of the matrix describes (an administration page that belongs to a role). It never widens anything: a list that cannot be read lets nobody in.
public static class DefinitionRoles
{
    public const string Property = "roles";
    public const int MaxRoles = 10;

    /// <summary>The role names of a payload; null when it names none.</summary>
    private static IReadOnlyList<string>? Of(JsonObject root)
        => root[Property] is not { } node ? null : node is JsonArray list ? list.Select(DataSourceDefinitionKind.Str).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).ToList() : [];

    /// <summary>The definition check: a list of 1 to <see cref="MaxRoles"/> role names; the conventional action of a key takes its rights from its record type.</summary>
    public static void Check(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Property] is not { } node) return;
        if (node is not JsonArray list || list.Count is < 1 or > MaxRoles || Of(root)!.Count != list.Count)
            errors.WrongType("/" + Property, $"roles is a list of 1 to {MaxRoles} role names: only a user in one of them may use this part.");
        if (Str(root["kind"]) == ActionConventions.Kind)
            errors.Unknown("/" + Property, "An action of kind convention takes its rights from its record type, not from roles.");
    }

    /// <summary>What a data source and an action (<paramref name="what"/>) are checked for first: the settings as they are read, the property names and the roles. Returns the payload as it is read.</summary>
    internal static JsonObject CheckHead(JsonObject root, CatalogInputs allowed, string what, List<DefinitionFieldError> errors)
    {
        root = ParameterSettings.Checked(root);
        errors.ExpectOnly(root, allowed, "", "a property of " + what);
        Check(root, errors);
        return root;
    }

    /// <summary>Whether a user with these roles may use the part: it names no role, or the user has one of them.</summary>
    public static bool Allow(JsonObject root, IReadOnlyCollection<string> roles) => HasOne(Of(root), roles);

    /// <summary>Whether the user has one of the roles that are <paramref name="wanted"/>; null wants none.</summary>
    private static bool HasOne(IEnumerable<string>? wanted, IReadOnlyCollection<string> roles) => wanted is null || wanted.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    /// <summary>SCRUM-1283: an executor's own decision before a run or a read: the permission of the definition (with its grants), its roles, and the roles its handler or provider asks for.</summary>
    public static async Task<bool> MayAsync(IDefinitionAccess access, string kind, string key, JsonObject root, IReadOnlyCollection<string>? wanted, IReadOnlyCollection<string> roles, CancellationToken ct)
        => await access.CanOpenAsync(kind, key, Str(root["permission"]), roles, ct) && Allow(root, roles) && HasOne(wanted, roles);
}
