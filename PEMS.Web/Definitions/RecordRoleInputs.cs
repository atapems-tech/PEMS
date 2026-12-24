using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a record that names a role in a text field (a rule table that says which role decides).
//
// 1. The choices of that field: the role names, or only the roles that hold a permission.
//      { "kind": "provider", "provider": "role-options", "parameters": { "permission": "Shop.Approve" } }
// 2. A root of a save rule and of a flow guard: whether the role a field names exists and holds a permission.
//      { "holds": { "approver": { "role": "approver-role", "permission": "Shop.Approve" }, "known": { "role": "approver-role" } },
//        "when": "not holds.known or (values['is-active'] and not holds.approver)", "message": { ... } }
//    holds.{name} is true when the field holds the name of an existing role and, with a permission, that role holds it. An empty field gives false.

/// <summary>The role names as the options of a field (value and label the role name), optionally only the roles that hold <c>permission</c> ("Module.Action").</summary>
public sealed class RoleOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider
{
    public const int MaxOptions = 1000;
    public string Key => "role-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters?["permission"] is { } p && RecordRuleHolds.Split(EntityJson.Str(p)) is null)
            errors.Add(new("/permission", "wrong-type", "Def_Err_Type", "permission is \"Module.Action\": only the roles that hold it are options."));
        return errors;
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var names = await db.Roles.AsNoTracking().Where(r => r.Name != null).OrderBy(r => r.Name).Select(r => r.Name!).Take(MaxOptions).ToListAsync(ct);
        if (RecordRuleHolds.Split(request.Parameters.GetValueOrDefault("permission")) is { } permission)
        {
            var permissions = scope.ServiceProvider.GetRequiredService<IPermissionService>();
            var holders = new List<string>();
            foreach (var n in names)
                if (await permissions.HasPermissionAsync([n], permission.Module, permission.Action)) holders.Add(n);
            names = holders;
        }
        return names.Select(n => new FieldOption { Value = n, Label = TranslatableText.Literal(n) }).ToList();
    }
}

/// <summary>One named test of a rule's <c>holds</c>: the role the field <see cref="RoleField"/> of the record names exists and holds <see cref="Permission"/> (null: it only exists).</summary>
public sealed record RecordRuleHold(string Name, string RoleField, string? Permission);

public static class RecordRuleHolds
{
    public const string Root = "holds";
    public const int Max = 5;
    private static readonly Regex HoldName = new("^[a-z][A-Za-z0-9]{0,39}$", RegexOptions.Compiled);

    /// <summary>"Module.Action" as its two parts (the action after the last dot), or null.</summary>
    public static (string Module, string Action)? Split(string? permission)
    {
        if (string.IsNullOrWhiteSpace(permission)) return null;
        var dot = permission.LastIndexOf('.');
        return dot <= 0 || dot == permission.Length - 1 ? null : (permission[..dot], permission[(dot + 1)..]);
    }

    public static IReadOnlyList<RecordRuleHold> Parse(JsonNode? node)
        => node is JsonObject holds
            ? holds.Where(h => h.Value is JsonObject o && EntityJson.Str(o["role"]) is not null).Select(h => new RecordRuleHold(h.Key, EntityJson.Str(h.Value!["role"])!, EntityJson.Str(h.Value!["permission"]))).ToList()
            : [];

    /// <summary>The definition check of a rule's <c>holds</c>; a rule that reads <c>holds.</c> declares it.</summary>
    public static void Validate(JsonNode? node, RecordType type, string? when, string at, List<DefinitionFieldError> errors)
    {
        if (node is null)
        {
            if (when is not null && when.Contains(Root + ".", StringComparison.Ordinal)) errors.Add(new($"{at}/{Root}", "required", "Def_Err_Required", "The rule reads holds, so it declares them."));
            return;
        }
        if (node is not JsonObject holds || holds.Count == 0 || holds.Count > Max) { errors.Add(new($"{at}/{Root}", "wrong-type", "Def_Err_Type", $"holds is an object of 1 to {Max} names, each {{ role (a text field of the record), permission (\"Module.Action\", optional) }}.")); return; }
        foreach (var (name, value) in holds)
        {
            var hat = $"{at}/{Root}/{name}";
            if (!HoldName.IsMatch(name)) errors.Add(new(hat, "invalid-name", "Def_Err_Key", "A holds name starts with a small letter and has letters and digits only."));
            if (value is not JsonObject h) { errors.Add(new(hat, "wrong-type", "Def_Err_Type", "A holds entry is { role, permission }.")); continue; }
            foreach (var p in h) if (!CatalogInputs.Of("rule.holds").Contains(p.Key)) errors.Add(new($"{hat}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a holds entry."));
            if (RecordFields.Of(type, EntityJson.Str(h["role"])) is not { Type: "text" }) errors.Add(new($"{hat}/role", "unknown-field", "Def_Err_UnknownField", "role is a text field of the record: it holds a role name."));
            if (h["permission"] is { } permission && Split(EntityJson.Str(permission)) is null) errors.Add(new($"{hat}/permission", "wrong-type", "Def_Err_Type", "permission is \"Module.Action\"."));
        }
    }

    /// <summary>The answers of <paramref name="holds"/> for <paramref name="row"/>, by name.</summary>
    public static async Task<IReadOnlyDictionary<string, object?>> ReadAsync(IServiceProvider services, PEMSDbContext db, IReadOnlyList<RecordRuleHold> holds, IReadOnlyDictionary<string, object?> row, CancellationToken ct)
    {
        var answers = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var h in holds)
        {
            var role = Convert.ToString(row.GetValueOrDefault(h.RoleField), CultureInfo.InvariantCulture)?.Trim();
            var held = !string.IsNullOrEmpty(role) && await db.Roles.AsNoTracking().AnyAsync(r => r.Name == role, ct);
            if (held && Split(h.Permission) is { } permission)
                held = await services.GetRequiredService<IPermissionService>().HasPermissionAsync([role!], permission.Module, permission.Action);
            answers[h.Name] = held;
        }
        return answers;
    }
}
