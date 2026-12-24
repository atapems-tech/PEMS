using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>The rules a row must pass before it is saved: <c>exists</c>, <c>tree</c>, <c>unique</c> and the validation of a service (<c>validate</c>).</summary>
public abstract partial class EntityWriteAction
{
    /// <summary>The refusal of the first rule that does not hold for the row about to be written; null = they pass.</summary>
    protected async Task<ActionOutcome?> CheckRowAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, object row, ActionInvocation invocation, CancellationToken ct)
        => await CheckExistsAsync(db, entity, p, row, ct)
            ?? await CheckTreeAsync(db, entity, p, row, ct)
            ?? await CheckUniqueAsync(db, entity, p, row, ct)
            ?? await ValidateWithOperationAsync(p, invocation, ct);

    // ------------------------------------------------------------------ exists and tree (SCRUM-1155)

    private async Task<ActionOutcome?> CheckExistsAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, object row, CancellationToken ct)
    {
        foreach (var rule in (p["exists"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var property = EntityJson.Str(rule["field"])!;
            if (entity.ClrType.GetProperty(property)!.GetValue(row) is not { } value) continue;   // empty: for required to refuse
            var target = catalog.Get(EntityJson.Str(rule["entity"]))!;
            if (await Call<Task<bool>>(typeof(EntityWriteAction), nameof(KeyExistsAsync), [target.ClrType], db, target.KeyProperty, value, EntityJson.Str(rule["active"]), ct)) continue;
            return ActionOutcome.Refused(FieldOf(p, property) ?? property, MessageOf(rule) ?? Msg("The selected item does not exist or is inactive.", "مورد انتخاب‌شده وجود ندارد یا غیرفعال است."));
        }
        return null;
    }

    private static TranslatableText? MessageOf(JsonObject rule) => rule["message"]?.Deserialize<TranslatableText>(PemsJson.Options);

    // over every row, as unique: existence is a fact for everyone
    private static Task<bool> KeyExistsAsync<T>(PEMSDbContext db, string keyProperty, object value, string? active, CancellationToken ct) where T : class
    {
        var rows = db.Set<T>().Where(EntityJson.KeyEquals<T>(keyProperty, value));
        var x = Expression.Parameter(typeof(T), "x");
        if (active is not null) rows = rows.Where(Where<T>(Expression.Property(x, active), x));
        return rows.AnyAsync(ct);
    }

    private static async Task<ActionOutcome?> CheckTreeAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, object row, CancellationToken ct)
    {
        if (p["tree"] is not JsonObject tree) return null;
        var parentProperty = EntityJson.Str(tree["parent"])!;
        var current = entity.ClrType.GetProperty(parentProperty)!.GetValue(row);
        if (current is null) return null;
        var field = FieldOf(p, parentProperty) ?? parentProperty;
        var self = EntityJson.Show(entity.ClrType.GetProperty(entity.KeyProperty)!.GetValue(row));
        var isNew = self is "" or "0";
        if (!isNew && EntityJson.Show(current) == self) return ActionOutcome.Refused(field, Msg("A row cannot be its own parent.", "یک ردیف نمی‌تواند والد خودش باشد."));
        for (var depth = 0; current is not null && depth < 100; depth++)
        {
            var (found, next) = await Call<Task<(bool, object?)>>(typeof(EntityWriteAction), nameof(ParentOfAsync), [entity.ClrType], db, entity.KeyProperty, parentProperty, current, ct);
            if (!found) return depth == 0 ? ActionOutcome.Refused(field, Msg("The parent does not exist.", "والد وجود ندارد.")) : null;
            if (!isNew && next is not null && EntityJson.Show(next) == self)
                return ActionOutcome.Refused(field, Msg("A row cannot move under its own descendant.", "یک ردیف نمی‌تواند زیر یکی از زیرمجموعه‌های خودش برود."));
            current = next;
        }
        return null;
    }

    /// <summary>Whether the row with this key exists, and its parent key.</summary>
    private static async Task<(bool, object?)> ParentOfAsync<T>(PEMSDbContext db, string keyProperty, string parentProperty, object key, CancellationToken ct) where T : class
    {
        var parents = await db.Set<T>().AsNoTracking().Where(EntityJson.KeyEquals<T>(keyProperty, key)).Select(Value<T>(parentProperty)).Take(1).ToListAsync(ct);
        return parents.Count == 0 ? (false, null) : (true, parents[0]);
    }

    // ------------------------------------------------------------------ unique

    protected static async Task<ActionOutcome?> CheckUniqueAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, object row, CancellationToken ct)
    {
        foreach (var rule in (p["unique"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var fields = EntityJson.Names(rule["fields"]);
            if (KindChecks.IsTrue(rule["ignoreEmpty"]) && fields.Any(f => entity.ClrType.GetProperty(f)!.GetValue(row) is null or "")) continue;
            var method = EntityJson.Str(rule["separator"]) is { Length: > 0 } ? nameof(ListTakenAsync) : nameof(TakenAsync);   // SCRUM-1093 (B5): a separated list against other properties
            if (!await Call<Task<bool>>(typeof(EntityWriteAction), method, [entity.ClrType], db, entity.KeyProperty, row, rule, fields, ct)) continue;
            var message = MessageOf(rule) ?? Msg("This already exists.", "این مورد از قبل وجود دارد.");
            var field = (p["map"] as JsonObject)?.FirstOrDefault(m => fields.Contains(EntityJson.Str(m.Value) ?? "")).Key;
            return field is null ? ActionOutcome.Refused(message) : ActionOutcome.Refused(field, message);
        }
        return null;
    }

    /// <summary>
    /// The rows a unique rule compares: only those it names (<c>where</c>, for example the active ones), never the row itself. SCRUM-1154: over every row, not the user's row scope: a unique value is
    /// unique for everyone (a rule that is per owner names the owner property in its fields).
    /// </summary>
    private static IQueryable<T> Others<T>(PEMSDbContext db, string keyProperty, object row, JsonObject rule) where T : class
    {
        IQueryable<T> rows = db.Set<T>().AsNoTracking();
        var x = Expression.Parameter(typeof(T), "x");
        if (AllSame(x, rule["where"] as JsonObject ?? []) is { } scope) rows = rows.Where(Where<T>(scope, x));
        var key = typeof(T).GetProperty(keyProperty)!;
        var self = key.GetValue(row);
        var isNew = self is null || Convert.ToDouble(self, CultureInfo.InvariantCulture) == 0;
        return isNew ? rows : rows.Where(Where<T>(Expression.Not(Same(x, key, self)), x));
    }

    // the text of a property as the rule compares it: without case, empty for none
    private static Expression Lower(Expression x, string property)
        => Expression.Call(Expression.Coalesce(Expression.Property(x, property), Expression.Constant("")), nameof(string.ToLower), Type.EmptyTypes);

    /// <summary>Whether another row has the same values; with <c>symmetric</c> a pair is the same in either order: (A, B) and (B, A).</summary>
    private static async Task<bool> TakenAsync<T>(PEMSDbContext db, string keyProperty, object row, JsonObject rule, IReadOnlyList<string> fields, CancellationToken ct) where T : class
    {
        if (fields.Count == 0) return false;
        var x = Expression.Parameter(typeof(T), "x");
        Expression Has(string column, string valueOf)
        {
            var property = typeof(T).GetProperty(column)!;
            var value = typeof(T).GetProperty(valueOf)!.GetValue(row);
            return property.PropertyType == typeof(string) ? Expression.Equal(Lower(x, column), Expression.Constant((value as string ?? "").Trim().ToLowerInvariant())) : Same(x, property, value);
        }
        var same = fields.Select(f => Has(f, f)).Aggregate(Expression.AndAlso);
        if (KindChecks.IsTrue(rule["symmetric"]) && fields.Count == 2) same = Expression.OrElse(same, Expression.AndAlso(Has(fields[0], fields[1]), Has(fields[1], fields[0])));
        return await Others<T>(db, keyProperty, row, rule).AnyAsync(Where<T>(same, x), ct);
    }

    /// <summary>
    /// SCRUM-1093 (B5): whether an item of the separated list in the rule's field is taken by another row: equal (case ignored) to one of its <c>against</c> properties, or to an item of it when that
    /// property is the list itself. The database narrows the rows with a contains test; the items are then compared whole.
    /// </summary>
    private static async Task<bool> ListTakenAsync<T>(PEMSDbContext db, string keyProperty, object row, JsonObject rule, IReadOnlyList<string> fields, CancellationToken ct) where T : class
    {
        string? TextOf(object of, string property) => typeof(T).GetProperty(property)!.GetValue(of) as string;
        var separator = EntityJson.Str(rule["separator"])!;
        var against = EntityJson.Names(rule["against"]);
        var items = Items(TextOf(row, fields[0]), separator).Select(i => i.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        if (items.Count == 0 || against.Count == 0) return false;
        var x = Expression.Parameter(typeof(T), "x");
        var holds = against.SelectMany(name => items.Select(item => (Expression)Expression.Call(Lower(x, name), nameof(string.Contains), Type.EmptyTypes, Expression.Constant(item)))).Aggregate(Expression.OrElse);
        var candidates = await Others<T>(db, keyProperty, row, rule).Where(Where<T>(holds, x)).ToListAsync(ct);
        bool Holds(T other, string name)
            => name == fields[0] ? Items(TextOf(other, name), separator).Intersect(items, StringComparer.OrdinalIgnoreCase).Any() : items.Contains(TextOf(other, name)?.Trim(), StringComparer.OrdinalIgnoreCase);
        return candidates.Any(c => against.Any(name => Holds(c, name)));
    }

    // ------------------------------------------------------------------ validate

    /// <summary>
    /// SCRUM-774: runs the named operation with the values of the form before the row is written; null = it passed (or none is named). SCRUM-1320: without a model it is a named function
    /// (<c>{ function, args }</c>), run by the function.call handler with the function's own permission.
    /// </summary>
    private async Task<ActionOutcome?> ValidateWithOperationAsync(JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (p["validate"] is not JsonObject validate) return null;
        using var scope = ActionScope.Open(scopes);
        IActionHandler? handler;
        if (validate["model"] is null) handler = scope.ServiceProvider.GetServices<IActionHandler>().OfType<FunctionCallAction>().FirstOrDefault();
        else
        {
            var operations = scope.ServiceProvider.GetService<OperationCatalog>();
            handler = operations?.Get(EntityJson.Str(validate["model"]), EntityJson.Str(validate["action"])) is null ? null : new OperationInvokeAction(scopes, operations);
        }
        if (handler is null) return NotSetUp();
        var outcome = await handler.ExecuteAsync(invocation with { Parameters = validate }, ct);
        return outcome.Ok ? null : outcome;
    }
}
