using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1000, ADR-0017: the permissions and roles of a module as a definition, instead of a C# seeder per module. A permission set declares the module's permissions (Module.Action), its roles and the
// default grants; PermissionSetApplier writes them when they are installed or published, additive only: a missing permission or role is created, a missing grant is added; nothing is renamed, deactivated or removed, and a grant an
// administrator switched off stays off. A set may grant only its own permissions (it cannot widen access to anything else), to its own roles or to roles that already exist (Admin, a platform role).

/// <summary>The <c>permission-set</c> definition kind: <c>{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { fa, en }, "destructive": false } ],
/// "roles": [ { "name": "ToolLoans.StoreKeeper", "title": { fa, en }, "description": { fa, en } } ], "grants": [ { "permission": "ToolLoans.View", "roles": ["ToolLoans.StoreKeeper"] } ] }</c>. SCRUM-1150: a grant may say <c>"keepActive": true</c> (switched on again at
/// start when an administrator switched it off), and <c>"separationOfDuties": [ { "first": "ToolLoans.Create", "second": "ToolLoans.Approve", "description": { fa, en } } ]</c> lists pairs of the set's
/// own permissions that one person may not both use on the same record (an active policy is added when none exists for the pair in either order). SCRUM-1270: <c>"replaces": [ { "permission":
/// "Survey.View", "by": ["survey.results.read"] } ]</c> carries the grants of an old permission of the module, of every role (custom roles and Admin too), to the permissions that replace it
/// (<see cref="PermissionSetApplier.CarryAsync"/>).</summary>
public sealed class PermissionSetKind : IDefinitionKind
{
    public static readonly Regex ModuleName = new("^[A-Z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    public static readonly Regex Name = new("^[A-Z][A-Za-z0-9]*\\.[A-Za-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    public static readonly Regex RoleName = new("^[A-Za-z][A-Za-z0-9]*(\\.[A-Za-z][A-Za-z0-9]*){0,3}$", RegexOptions.Compiled);

    public string Key => "permission-set";

    /// <summary>
    /// SCRUM-1270 (design §3.4d): a permission the module's models and screens derive, <c>m.x.read</c>, <c>m.x.write</c>, <c>m.x.delete</c>, <c>m.x.{transition}</c> or <c>m.s.read</c>, with
    /// <c>m</c> the module's slug. A set grants it to its roles without declaring it (the model adds the permission, <see cref="ModelPermissions"/>).
    /// </summary>
    public static bool IsDerived(string? module, string? name)
    {
        if (module is null || name is null) return false;
        var parts = name.Split('.');
        return parts.Length == 3 && parts.All(Slug.IsValid) && Slug.PascalName(parts[0]) == module;
    }

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A permission set is an object.")];
        foreach (var p in root) if (!CatalogInputs.Of("permission-set").Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a permission set."));
        var module = EntityJson.Str(root["module"]);
        if (module is null || !ModuleName.IsMatch(module)) { errors.Add(new("/module", "required", "Def_Err_Required", "module is the module name in PascalCase (the first part of every permission and role name).")); return errors; }

        var set = new Parts(root, module, new(StringComparer.OrdinalIgnoreCase), errors);
        set.Permissions();
        set.Roles();
        set.Grants();
        PermissionDefaults.Check(root, errors);
        EntityCatalogDefaults.Check(root, errors);
        set.Replaces();
        set.SeparationOfDuties();
        return errors;
    }

    /// <summary>The check of the lists of one set, in their order: what <c>permissions</c> declares, the lists after it may name.</summary>
    private sealed record Parts(JsonObject Root, string Module, HashSet<string> Declared, List<DefinitionFieldError> Errors)
    {
        public void Permissions()
        {
            // SCRUM-1270: a set of a module on the four kinds may declare none and grant only the permissions its models derive
            if (Root["permissions"] is null or JsonArray { Count: 0 } && !new[] { "grants", "matrix", "actions", "roles" }.Any(s => Root[s] is JsonArray { Count: > 0 }) && Root["entities"] is not JsonObject { Count: > 0 })
                Add("/permissions", "required", "Def_Err_Required", "A permission set declares at least one permission, grants the permissions its module's models derive, declares roles, or gives default rows (matrix, actions).");
            foreach (var (p, at) in Each("permissions", "permission", "name, title, destructive", CatalogInputs.Of("permission-set.permission")))
            {
                Named(p, at, Declared, n => Name.IsMatch(n) && IsOwn(n), "permission", $"A permission is named {Module}.Action.");
                Label(p, at);
                Errors.Expect(p["destructive"], IsYesNo, $"{at}/destructive", "destructive is true or false.");
            }
        }

        public void Roles()
        {
            var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (role, at) in Each("roles", "role", "name, title, description", CatalogInputs.Of("permission-set.role")))
            {
                var system = PermissionSetApplier.Is(role["system"]);   // SCRUM-1151: a base role of the platform belongs to no module
                Named(role, at, roles, n => RoleName.IsMatch(n) && (system || IsOwn(n)), "role", $"A role of the module is named {Module}.Role.");
                Label(role, at);
                foreach (var word in new[] { "domain", "category" })
                    if (system && EntityJson.Str(role[word]) is null) Add($"{at}/{word}", "required", "Def_Err_Required", $"A base role names its {word}.");
                Errors.Expect(role["sortOrder"], n => n is JsonValue number && number.TryGetValue<int>(out _), $"{at}/sortOrder", "sortOrder is a whole number.");
            }
        }

        public void Grants()
        {
            foreach (var (grant, at) in Each("grants", "grant", "permission, roles", CatalogInputs.Of("permission-set.grant")))
            {
                Errors.Expect(grant["keepActive"], IsYesNo, $"{at}/keepActive", "keepActive is true or false.");
                if (!Gives(EntityJson.Str(grant["permission"])))
                    Add($"{at}/permission", "not-declared", "Def_Err_Unknown", "A set grants only the permissions it declares, or those its module's models derive (module.model.action).");
                if (EntityJson.Names(grant["roles"]) is not { Count: > 0 } names || names.Any(n => !RoleName.IsMatch(n)))
                    Add($"{at}/roles", "required", "Def_Err_Required", "A grant names one or more roles (of this set or existing ones).");
            }
        }

        /// <summary>SCRUM-1270: the old permissions of the module and the permissions that replace them (declared by the set or derived by its models).</summary>
        public void Replaces()
        {
            var olds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (item, at) in Each("replaces", "replacement", "permission, by", CatalogInputs.Of("permission-set.replacement")))
            {
                var old = EntityJson.Str(item["permission"]);
                if (old is null || !Name.IsMatch(old) || !IsOwn(old)) Add($"{at}/permission", "invalid-name", "Def_Err_Key", $"permission is an old permission of the module, named {Module}.Action.");
                else if (Declared.Contains(old)) Add($"{at}/permission", "invalid-name", "Def_Err_Key", "A permission the set still declares is not replaced.");
                else if (!olds.Add(old)) Add($"{at}/permission", "duplicate", "Def_Err_Duplicate", $"'{old}' is replaced twice.");
                var by = EntityJson.Names(item["by"]);
                if (by.Count == 0) Add($"{at}/by", "required", "Def_Err_Required", "by names the permissions that replace it.");
                else if (by.FirstOrDefault(n => !Gives(n)) is { } unknown)
                    Add($"{at}/by", "not-declared", "Def_Err_Unknown", $"'{unknown}' is neither declared by the set nor derived by its module's models (module.model.action).");
            }
        }

        /// <summary>SCRUM-1150: separation of duties over the set's own permissions.</summary>
        public void SeparationOfDuties()
        {
            foreach (var (pair, at) in Each("separationOfDuties", "separation of duties", "first, second, description", CatalogInputs.Of("permission-set.separation")))
            {
                var (first, second) = (EntityJson.Str(pair["first"]), EntityJson.Str(pair["second"]));
                foreach (var (side, named) in new[] { ("first", first), ("second", second) })
                    if (!Gives(named)) Add($"{at}/{side}", "not-declared", "Def_Err_Unknown", "A separation of duties names permissions the set declares.");
                if (Gives(second) && string.Equals(first, second, StringComparison.OrdinalIgnoreCase)) Add($"{at}/second", "duplicate", "Def_Err_Duplicate", "A separation of duties names two different permissions.");
                DataSourceDefinitionKind.CheckLabel(pair["description"], $"{at}/description", Errors);
            }
        }

        private bool IsOwn(string name) => name.StartsWith(Module + ".", StringComparison.Ordinal);

        private bool Gives(string? permission) => Declared.Contains(permission ?? "") || IsDerived(Module, permission);

        private void Add(string at, string code, string text, string message) => Errors.Add(new(at, code, text, message));

        /// <summary>The objects of the list <paramref name="part"/> with their places; a list, an item or a property that is none is an error.</summary>
        private IEnumerable<(JsonObject Item, string At)> Each(string part, string item, string shape, CatalogInputs inputs)
        {
            Errors.Expect(Root[part], n => n is JsonArray, "/" + part, $"{part} is a list.");
            var list = Root[part] as JsonArray ?? [];
            for (var i = 0; i < list.Count; i++)
            {
                var at = $"/{part}/{i}";
                if (list[i] is not JsonObject found) { Add(at, "wrong-type", "Def_Err_Type", $"A {item} is an object {{ {shape} }}."); continue; }
                foreach (var x in found) if (!inputs.Contains(x.Key)) Add($"{at}/{x.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of a {item}.");
                yield return (found, at);
            }
        }

        private void Named(JsonObject item, string at, HashSet<string> taken, Func<string, bool> right, string what, string rule)
        {
            if (EntityJson.Str(item["name"]) is not { } name || !right(name)) Add($"{at}/name", "invalid-name", "Def_Err_Key", rule);
            else if (!taken.Add(name)) Add($"{at}/name", "duplicate", "Def_Err_Duplicate", $"The {what} '{name}' is declared twice.");
        }

        private void Label(JsonObject item, string at)
        {
            DataSourceDefinitionKind.CheckLabel(item["title"], $"{at}/title", Errors);
            if (item["description"] is { } description) DataSourceDefinitionKind.CheckLabel(description, $"{at}/description", Errors);
        }
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
