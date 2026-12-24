using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The values a write puts in a row: the posted ones (<c>map</c>), the steps of <c>transform</c>, <c>required</c>, <c>defaults</c> and <c>fallbacks</c>.</summary>
public abstract partial class EntityWriteAction
{
    private static bool IsBlank(object? value) => value is null || value is string text && string.IsNullOrWhiteSpace(text);

    private static bool IsClock(JsonNode? value) => EntityJson.Str(value) is "$now" or "$today";

    // the form field the map writes this property from
    private static string? FieldOf(JsonObject p, string property) => (p["map"] as JsonObject)?.FirstOrDefault(m => EntityJson.Str(m.Value) == property).Key;

    /// <summary>
    /// Applies the mapped form values to a row; the first value that does not fit refuses on its field. SCRUM-1064: then the <c>transform</c> steps run, before <c>required</c>; the signed-in
    /// <paramref name="user"/> gives the user values they name, and SCRUM-1083 <paramref name="copied"/> what the copyFrom steps copy (<see cref="CopiedAsync"/>).
    /// </summary>
    protected static ActionOutcome? Apply(EntityRegistration entity, JsonObject p, ActionInvocation invocation, object row, SignedInUser? user = null, IReadOnlyDictionary<JsonObject, object?>? copied = null)
    {
        foreach (var (field, property) in (JsonObject)p["map"]!)
        {
            var pi = entity.ClrType.GetProperty(EntityJson.Str(property)!)!;
            var posted = invocation.Values.GetValueOrDefault(field);
            var value = EntityJson.Convert(pi.PropertyType, posted);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(field, Msg("The value is not valid.", "مقدار معتبر نیست."));
            if (EntityConstraints.Check(pi, field, posted) is { } invalid) return invalid;   // SCRUM-373: the declared length and range, checked by the one validator
            EntityJson.SetValue(pi, row, value);
        }
        var transform = p["transform"] as JsonObject ?? [];
        foreach (var (name, steps) in transform)
            if (!Transform(entity, p, name, steps, invocation, row, user, copied)) return ActionOutcome.Refused(Msg("The value could not be worked out.", "مقدار محاسبه نشد."));
        foreach (var name in EntityJson.Names(p["required"]))
        {
            var field = FieldOf(p, name);
            // a required value type (an int key) is missing when nothing was posted, not when it is 0; a transformed property is required on its value after the steps
            var missing = field is not null && !transform.ContainsKey(name)
                ? string.IsNullOrWhiteSpace(invocation.Values.GetValueOrDefault(field))
                : IsBlank(entity.ClrType.GetProperty(name)!.GetValue(row));
            if (missing) return ActionOutcome.Refused(field ?? name, Msg("This field is required.", "این فیلد الزامی است."));
        }
        return null;
    }

    /// <summary>
    /// SCRUM-1064: runs the <c>transform</c> steps of one property on the row after the map; false when a value could not be worked out. The property is blank when its form field was posted empty
    /// (or not posted), until a step has set it, or, unmapped, when its value is null or empty text; <c>blankBelow</c> makes a number below it blank too.
    /// </summary>
    private static bool Transform(EntityRegistration entity, JsonObject p, string property, JsonNode? steps, ActionInvocation invocation, object row, SignedInUser? user,
        IReadOnlyDictionary<JsonObject, object?>? copied)
    {
        var pi = entity.ClrType.GetProperty(property)!;
        var postedBlank = FieldOf(p, property) is { } field && string.IsNullOrWhiteSpace(invocation.Values.GetValueOrDefault(field));
        foreach (var step in (steps as JsonArray ?? []).OfType<JsonObject>())
        {
            var kind = EntityJson.Str(step["kind"]);
            var current = pi.GetValue(row);
            var blank = postedBlank || IsBlank(current);
            if (kind is "upper" or "lower" or "list")
            {
                // SCRUM-1093 (B5): normalizes the text the map or an earlier step set; a blank value stays as it is
                if (current is string text && !IsBlank(text)) EntityJson.SetValue(pi, row, Normalize(kind, text, step));
                continue;
            }
            if (kind == "default")
            {
                if (!blank && !IsBelow(current, step["blankBelow"])) continue;
                SetDefault(pi, row, step["value"], user);
            }
            else if (kind is "compute" or "copyFrom")
            {
                // SCRUM-1083 (B8): with whenBlank the step sets only a blank property (so steps can fall back one after the other); without it the step always sets the property
                if (!blank && KindChecks.IsTrue(step["whenBlank"])) continue;
                object? value = null;
                if (kind == "copyFrom" && copied?.TryGetValue(step, out value) != true) continue;   // a blank id copies nothing
                if (kind == "compute" && !TryCompute(step, EntityJson.Row(row, entity), invocation, out value)) return false;
                var converted = value is System.Collections.IEnumerable and not string ? new EntityJson.NotConvertible() : EntityJson.Convert(pi.PropertyType, value is null ? null : EntityJson.Show(value));
                if (converted is EntityJson.NotConvertible) return false;
                EntityJson.SetValue(pi, row, converted);
            }
            else continue;
            postedBlank = false;
        }
        return true;
    }

    private static bool IsBelow(object? current, JsonNode? limit)
        => limit is JsonValue below && below.TryGetValue<decimal>(out var least) && current is IConvertible number && Convert.ToDecimal(number, CultureInfo.InvariantCulture) < least;

    private static bool TryCompute(JsonObject step, IReadOnlyDictionary<string, object?> row, ActionInvocation invocation, out object? value)
    {
        value = null;
        try
        {
            value = ExpressionCompiler.Compile(EntityJson.Str(step["expression"])!, EntityJson.RuleRoots).Evaluate(EntityJson.RuleContext(row, invocation.Values, invocation.UserName, invocation.Roles));
            return true;
        }
        catch (ExpressionException) { return false; }
    }

    /// <summary>
    /// SCRUM-1093 (B5): the text of an <c>upper</c>, <c>lower</c> or <c>list</c> step. A list is split on its <c>separator</c>, each item trimmed, empty and repeated items (case ignored) dropped,
    /// and joined with <c>join</c> (default: the separator); with no item left the property is blank (null when it may be null).
    /// </summary>
    private static string? Normalize(string kind, string value, JsonObject step)
    {
        if (kind == "upper") return value.ToUpperInvariant();
        if (kind == "lower") return value.ToLowerInvariant();
        var separator = EntityJson.Str(step["separator"])!;
        var items = Items(value, separator);
        return items.Count > 0 ? string.Join(EntityJson.Str(step["join"]) ?? separator, items) : null;
    }

    /// <summary>SCRUM-1093 (B5): the items of a separated list: trimmed, without empty ones, each once (case ignored), in their order.</summary>
    private static List<string> Items(string? value, string separator)
        => (value ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // ------------------------------------------------------------------ defaults and fallbacks

    /// <summary>The <c>defaults</c> of a new row, after its map.</summary>
    protected static void ApplyDefaults(EntityRegistration entity, JsonObject p, object row, SignedInUser? user)
    {
        foreach (var (name, value) in p["defaults"] as JsonObject ?? []) SetDefault(entity.ClrType.GetProperty(name)!, row, value, user);
    }

    /// <summary>SCRUM-1155: sets each fallback whose property is empty (null or blank text) after the form.</summary>
    protected static void ApplyFallbacks(EntityRegistration entity, JsonObject p, object row, SignedInUser? user)
    {
        foreach (var (name, value) in p["fallbacks"] as JsonObject ?? [])
        {
            var pi = entity.ClrType.GetProperty(name)!;
            if (!IsBlank(pi.GetValue(row))) continue;
            if (IsClock(value)) pi.SetValue(row, EntityJson.Str(value) == "$now" ? DateTime.Now : DateTime.Today);
            else SetDefault(pi, row, value, user);
        }
    }

    /// <summary>
    /// SCRUM-1064: sets a value of <c>defaults</c> or of a transform step. A user value is resolved on the server; a user without it (no linked employee) gives null, and a property that cannot be
    /// null is then left as it is (a required one is refused by <c>required</c>).
    /// </summary>
    private static void SetDefault(PropertyInfo pi, object row, JsonNode? value, SignedInUser? user)
    {
        if (!EntityFilters.IsUserValue(value)) { EntityJson.SetValue(pi, row, EntityJson.Convert(pi.PropertyType, value)); return; }
        var text = user?.Value((string)value!);
        if (text is null && !EntityExpressions.CanBeEmpty(pi.PropertyType)) return;
        var converted = EntityJson.Convert(pi.PropertyType, text);
        if (converted is not EntityJson.NotConvertible) EntityJson.SetValue(pi, row, converted);
    }

    /// <summary>SCRUM-1064: the signed-in user of the invocation, by the one resolver of the user values (<see cref="SignedInUser"/>); null when <c>defaults</c> and <c>transform</c> name no user value.</summary>
    protected SignedInUser? UserOf(JsonObject p, ActionInvocation invocation)
    {
        var steps = (p["transform"] as JsonObject ?? []).Select(t => t.Value).OfType<JsonArray>().SelectMany(list => list.OfType<JsonObject>());
        if (!(p["defaults"] as JsonObject ?? []).Any(d => EntityFilters.IsUserValue(d.Value)) && !steps.Any(step => EntityFilters.IsUserValue(step["value"]))) return null;
        using var scope = ActionScope.Open(scopes);
        return SignedInUser.From(scope.ServiceProvider, invocation.UserName);
    }

    // ------------------------------------------------------------------ what the copyFrom steps copy

    /// <summary>
    /// SCRUM-1083 (B8, W1): reads what the copyFrom steps copy, before the transform runs (it is synchronous): each source row by the id in its key field, or by the id a nested source gives, with
    /// the related entity's own read rights (SCRUM-1086: or a field grant covering the copied property) and row scope. A blank id copies nothing (the step is skipped); a row that does not exist, or that the user may not read, refuses the write.
    /// </summary>
    protected async Task<(Dictionary<JsonObject, object?> Copied, ActionOutcome? Refused)> CopiedAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var copied = new Dictionary<JsonObject, object?>();
        var steps = (p["transform"] as JsonObject ?? []).Select(t => t.Value).OfType<JsonArray>().SelectMany(list => list.OfType<JsonObject>());
        foreach (var step in steps.Where(s => EntityJson.Str(s["kind"]) == "copyFrom"))
        {
            var (found, value) = await ReadSourceAsync(db, step, invocation, ct);
            if (found == false) return (copied, ActionOutcome.Refused(Msg("The related record was not found.", "رکورد مرتبط پیدا نشد.")));
            if (found == true) copied[step] = value;
        }
        return (copied, null);
    }

    /// <summary>SCRUM-1083: the value of one source: found (true) with the property's value, blank id (null), or not found / not readable (false).</summary>
    private async Task<(bool? Found, object? Value)> ReadSourceAsync(PEMSDbContext db, JsonObject source, ActionInvocation invocation, CancellationToken ct)
    {
        string? id;
        if (source["key"] is JsonObject hop)
        {
            var (hopFound, hopValue) = await ReadSourceAsync(db, hop, invocation, ct);
            if (hopFound != true) return (hopFound, null);
            id = EntityJson.Show(hopValue);
        }
        else id = invocation.Values.GetValueOrDefault(EntityJson.Str(source["key"]) ?? "");
        if (string.IsNullOrWhiteSpace(id)) return (null, null);
        var related = catalog.Get(EntityJson.Str(source["entity"]))!;
        using var scope = ActionScope.Open(scopes);
        // SCRUM-1086 (B8): the entity's read, or field grants that cover the property this step copies (a finding creator copies an inspection's date without reading the whole record)
        var property = EntityJson.Str(source["property"])!;
        if (await EntityAccess.ReadableAsync(scope.ServiceProvider, related, invocation.Roles, ct) is not { } readable || !EntityAccess.Covers(readable, related, [property])) return (false, null);
        var visible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, related, invocation.Roles, invocation.UserName, ct, catalog: catalog);
        var row = await EntityRows.FindAsync(db, related, id, visible, ct);
        return row is null ? (false, null) : (true, related.ClrType.GetProperty(property)!.GetValue(row));
    }
}
