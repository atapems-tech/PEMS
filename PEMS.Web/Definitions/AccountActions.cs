using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Shared.Security;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3): the sign-in accounts of the platform for a definition; the account tables are no model (they hold password hashes), so these two parts are the only way to them.
//
// account.create (a step, or an action): a new account without any role for a person, with a random one-time password that is shown once and must be changed at the first sign-in:
//   { "handler": "account.create", "when": "values.wantsAccount == 'true'",
//     "values": { "userName": "field:userName", "email": "field:email", "fullName": "step:v.fullName", "employeeId": "step:person.id" },
//     "parameters": { "secret": { "title": { en, fa }, "label": { en, fa }, "note": { en, fa }, "backUrl": "/p/people", "backLabel": { en, fa } } } }
// Refused: no user name, a name in use, a person who has an account, and what the account rules refuse. The password goes only into the page that shows it (never into the values of a later
// step, a redirect or a log). It returns id.
//
// accounts (a grid source): the account of one person: { "provider": "accounts", "parameters": { "employeeId": "param:id" } } gives id, userName, isActive and roles (their names, comma separated).
public static class AccountRights
{
    /// <summary>Who may use the two parts, whatever a definition says; a definition may narrow it (roles, permission), never widen it.</summary>
    public static readonly IReadOnlyCollection<string> Roles = [SystemRoles.SystemAdmin, SystemRoles.EngineeringManager];
}

public sealed class AccountCreateAction(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys
{
    public const string HandlerKey = "account.create";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:account.create"), SecretProperties = CatalogInputs.Of("action:account.create.secret");
    private static readonly string[] Texts = ["title", "label", "note", "backLabel"];
    private static ActionOutcome Refuse(string en, string fa) => ActionOutcome.Refused(TranslatableText.Of(("en", en), ("fa", fa)));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => AccountRights.Roles;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["id"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var name in Properties.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of account.create."));
        if (parameters?["secret"] is not JsonObject secret) { errors.Add(new("/secret", "required", "Def_Err_Required", "secret holds the texts of the page that shows the one-time password.")); return errors; }
        foreach (var name in SecretProperties.Unknown(secret)) errors.Add(new("/secret/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a part of secret."));
        foreach (var name in Texts) if (Text(secret, name) is null) errors.Add(new("/secret/" + name, "required", "Def_Err_Required", $"{name} is a text in fa and en."));
        if (secret["backUrl"] is { } back && EntityJson.Str(back)?.StartsWith('/') != true) errors.Add(new("/secret/backUrl", "wrong-type", "Def_Err_Type", "backUrl is an address of this site."));
        return errors;
    }

    private static TranslatableText? Text(JsonObject secret, string name)
        => secret[name] is JsonObject text && EntityJson.Str(text["en"]) is { Length: > 0 } en && EntityJson.Str(text["fa"]) is { Length: > 0 } fa ? TranslatableText.Of(("en", en), ("fa", fa)) : null;

    /// <summary>The page that shows <paramref name="password"/> once. Pure.</summary>
    public static ActionSecret Secret(JsonObject secret, string password)
        => new(Text(secret, "title")!, Text(secret, "note"), [new SecretItem(Text(secret, "label")!, password)], EntityJson.Str(secret["backUrl"]), Text(secret, "backLabel")!);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters?["secret"] is not JsonObject secret || ValidateParameters(invocation.Parameters).Count > 0) return Refuse("The action is not set up.", "کنش درست تنظیم نشده است.");
        string? Value(string name) => invocation.Values.GetValueOrDefault(name)?.Trim() is { Length: > 0 } text ? text : null;
        if (Value("userName") is not { } userName) return Refuse("A user name is required for an account.", "برای ساخت یوزر، نام کاربری الزامی است.");
        if (!int.TryParse(Value("employeeId"), out var employeeId) || employeeId <= 0) return Refuse("The account needs a person.", "حساب کاربری به یک فرد نیاز دارد.");

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PEMSDbContext>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        if (await users.FindByNameAsync(userName) is not null) return Refuse($"The user name '{userName}' is already used.", $"نام کاربری «{userName}» قبلاً استفاده شده است.");
        if (!await db.Employees.AnyAsync(e => e.EmployeeId == employeeId, ct)) return Refuse("The person was not found.", "کارمند پیدا نشد.");
        if (await db.Users.AnyAsync(u => u.EmployeeId == employeeId, ct)) return Refuse("This person already has an account.", "این کارمند هم‌اکنون حساب کاربری دارد.");

        var password = TemporaryPasswordGenerator.Generate();   // SCRUM-17: random per account, shown once, never a fixed default
        var account = new ApplicationUser
        {
            UserName = userName, Email = Value("email"), EmailConfirmed = true, FullName = Value("fullName") ?? userName, IsActive = true, EmployeeId = employeeId, MustChangePassword = true, CreatedDate = DateTime.Now
        };
        var created = await users.CreateAsync(account, password);
        if (!created.Succeeded)
        {
            var problems = string.Join(", ", created.Errors.Select(e => e.Description));
            return Refuse("The account was not created: " + problems, "ساخت یوزر ناموفق بود: " + problems);
        }
        await services.GetRequiredService<IUserRoleAssignmentSynchronizer>().SyncAsync(account.Id, ct);
        return ActionOutcome.Revealed(Secret(secret, password)) with { Returned = new Dictionary<string, string?> { ["id"] = account.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) } };
    }
}

/// <summary><c>accounts</c>: the sign-in account of one person with its role names (see the head of this file).</summary>
public sealed class AccountsProvider(IServiceScopeFactory? scopes = null) : IGridDataProvider
{
    public const string ProviderKey = "accounts";
    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => AccountRights.Roles;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:accounts");
    private const string Prefix = "param:";

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var name in Properties.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of accounts."));
        if (EntityJson.Str(parameters?["employeeId"]) is not { } text || !text.StartsWith(Prefix, StringComparison.Ordinal) || !RecordSql.IsName(text[Prefix.Length..]))
            errors.Add(new("/employeeId", "required", "Def_Err_Required", "employeeId is param:name, the request parameter that names the person: the accounts are never listed."));
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var name = request.Parameters.GetValueOrDefault("employeeId")?[Prefix.Length..] ?? "";
        var asked = request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(name);
        if (scopes is null || !int.TryParse(asked, out var employeeId)) return ([], 0);
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var account = await db.Users.AsNoTracking().Where(u => u.EmployeeId == employeeId).OrderBy(u => u.Id).Select(u => new { u.Id, u.UserName, u.IsActive }).FirstOrDefaultAsync(ct);
        if (account is null) return ([], 0);
        var roles = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == account.Id orderby r.Name select r.Name!).ToListAsync(ct);
        return ([new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = account.Id, ["userName"] = account.UserName, ["isActive"] = account.IsActive, ["roles"] = string.Join(", ", roles) }], 1);
    }
}
