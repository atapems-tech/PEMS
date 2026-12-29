using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The grid provider <c>user-row</c>: one row about the reader, whose columns are expressions over <c>user</c> (<c>computed</c>) or texts of their own
/// employee record (<c>employee</c>).</summary>
public sealed class UserRowProvider(IServiceScopeFactory scopes) : DefinitionHandler("user-row"), IGridDataProvider
{
    /// <summary>What a reader may see of their own employee record here.</summary>
    public static readonly IReadOnlyList<string> EmployeeFields = ["PersonnelCode", "FirstName", "LastName", "Position", "Email", "Phone", "PhotoPath",
        "SignaturePath"];
    private static readonly System.Text.RegularExpressions.Regex Slot = new(@"\{([A-Za-z]+)\}"), Column = new("^[A-Za-z][A-Za-z0-9]{0,60}$");

    /// <summary>The texts of the reader's own employee record; every one is empty without a record. Pure.</summary>
    public static Dictionary<string, object?> OfEmployee(JsonObject texts, PEMS.Domain.Entities.Employee? employee)
        => texts.ToDictionary(t => t.Key, t => (object?)(employee is null ? "" : Slot.Replace(Str(t.Value) ?? "",
            m => EmployeeFields.Contains(m.Groups[1].Value)
                ? Convert.ToString(typeof(PEMS.Domain.Entities.Employee).GetProperty(m.Groups[1].Value)?.GetValue(employee), CultureInfo.InvariantCulture)
                ?? "" : "").Trim()), StringComparer.Ordinal);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["employee"] is { } own)
        {
            if (own is not JsonObject { Count: > 0 and <= 20 } texts
                || texts.Any(t => !RecordSql.IsName(t.Key) && !Column.IsMatch(t.Key) || Str(t.Value) is not { Length: > 0 and <= 300 }))
                errors.WrongType("/employee", "employee maps a column to a text with {Property} of the reader's employee record in it.");
            else foreach (var (name, text) in texts)
                foreach (var asked in Slot.Matches(Str(text)!).Select(m => m.Groups[1].Value).Where(f => !EmployeeFields.Contains(f)))
                    errors.UnknownField("/employee/" + name, $"'{asked}' is not one of {string.Join(", ", EmployeeFields)}.");
        }
        if (parameters?["computed"] is null && parameters?["employee"] is not null) return;
        if (parameters?["computed"] is not JsonArray computed || computed.Count == 0)
            errors.Required("/computed", "computed is the list of the row's columns: { name, expression over user, texts }.");
        else
        {
            RecordReadColumns.Check(new JsonObject { ["computed"] = computed.DeepClone() }, [], errors);
            if (computed.OfType<JsonObject>().Any(c => c["gate"] is not null))
                errors.WrongType("/computed", "A column of user-row is an expression; it has no row to ask a gate for.");
        }
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var computed = request.Parameters.Json("computed") as JsonArray;
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = 1 };
        var expressions = (computed ?? []).OfType<JsonObject>().Select(c => Str(c["expression"])).OfType<string>().ToList();
        var asked = expressions.SelectMany(x => PEMS.Application.Expressions.ExpressionCompiler.TryCompile(x, out var e, out _, RecordReadColumns.Roots)
            ? e!.Permissions : []).Distinct(StringComparer.Ordinal).ToList();
        var permissions = new List<string>();
        foreach (var permission in asked)
            if (await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(permission, request.Roles, ct)) permissions.Add(permission);
        var user = await RecordReadColumns.UserAsync(services.GetRequiredService<PEMSDbContext>(), request.UserName, request.Roles, expressions, ct);
        RecordReadColumns.FillComputed([row], computed, user, permissions, Clock.Now, request.Culture, RecordReadColumns.SiteOf(services));
        if (request.Parameters.GetValueOrDefault("employee") is { } own && JsonNode.Parse(own) is JsonObject texts)
        {
            var mine = SignedInUser.From(services, request.UserName).EmployeeId;
            var employee = mine is { } id ? await services.GetRequiredService<PEMSDbContext>().Employees.AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == id, ct) : null;
            foreach (var (name, value) in OfEmployee(texts, employee)) row[name] = value;
        }
        return ([row], 1);
    }
}
