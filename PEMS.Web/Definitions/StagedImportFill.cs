using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): the values a NEW record of a staged import takes at the commit from the rows it points to (profile property fill of record.import.stage). A line of a file names a
// master row by its text (a lookup); what the record must also keep of that master row at the moment it is written (a flag worked out from its limits, the profile it follows and the version
// of it, the grade of a value on a scale of ranges) is read here, in the commit's transaction, just before the record is written. All of it is data of the profile; no module, model, table,
// status or field name is known here.
//   fill: { read: [ { as, entity, id } | { as, entity, where, band } ], set: { field: expression } }
//     read   one row of a catalog entity under the name `as`, in order (a later read may use an earlier one): by its key (`id`, an expression), or the first row (lowest key) that holds the
//            `where` values (a Readable property to an expression; a value that is not a text is a literal). No row, an empty key or an empty where value: the name is an empty object.
//            Only the Readable properties of the entity catalog are read (the rights decision of the staged import: the profile's permission stands for the entity's own).
//     band   of the where rows, the one whose range holds `value` (an expression): `low` and `high` name the properties of the bounds (an empty bound is open), `lowInclusive` and
//            `highInclusive` the yes/no properties that say whether the bound itself is inside (default yes). With `by` and `order`, the row whose `by` text comes first in `order` wins and a
//            row of another text is left out (the worst grade of overlapping ranges); without them the lowest key.
//     set    a field of the record to an expression (ADR-0015) over `values` (the record about to be written, slugs by index: values['reading-date']) and the read names; in order, a later
//            one sees the earlier results. The result is converted as the field's own text would be; one that does not fit refuses the line (it stays pending with the reason).
public static class StagedImportFill
{
    public const string Property = "fill";
    public const string ValuesRoot = "values";
    public const int MaxReads = 8;

    private static readonly Regex ReadName = new("^[a-z][A-Za-z0-9]{0,39}$", RegexOptions.Compiled);
    private static readonly Regex PropertyName = new("^[A-Za-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    private static readonly string[] BandProperties = ["low", "high", "lowInclusive", "highInclusive", "by"];

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static decimal? Number(object? v) => v switch
    {
        null or DBNull => null,
        decimal d => d,
        double or float or int or long or short or byte => Convert.ToDecimal(v, CultureInfo.InvariantCulture),
        string s when decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    /// <summary>
    /// The row a read stands for among <paramref name="rows"/> (in key order). Without <paramref name="band"/>: the first. With it: the rows whose range holds <paramref name="value"/>, and of
    /// them the one whose <c>by</c> text comes first in <c>order</c> (else the first); null when no row holds the value or the value is no number.
    /// </summary>
    public static IReadOnlyDictionary<string, object?>? Pick(JsonObject? band, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, object? value)
    {
        if (band is null) return rows.Count > 0 ? rows[0] : null;
        if (Number(value) is not { } v) return null;
        var low = EntityJson.Str(band["low"]);
        var high = EntityJson.Str(band["high"]);
        var lowInclusive = EntityJson.Str(band["lowInclusive"]);
        var highInclusive = EntityJson.Str(band["highInclusive"]);
        static bool Inside(IReadOnlyDictionary<string, object?> row, string? flag) => flag is null || row.GetValueOrDefault(flag) is not false;
        bool Holds(IReadOnlyDictionary<string, object?> row)
        {
            if (low is not null && Number(row.GetValueOrDefault(low)) is { } from && (Inside(row, lowInclusive) ? v < from : v <= from)) return false;
            if (high is not null && Number(row.GetValueOrDefault(high)) is { } to && (Inside(row, highInclusive) ? v > to : v >= to)) return false;
            return true;
        }
        var held = rows.Where(Holds).ToList();
        if (EntityJson.Str(band["by"]) is not { } by || band["order"] is not JsonArray order) return held.Count > 0 ? held[0] : null;
        foreach (var rank in EntityJson.Names(order))
            if (held.FirstOrDefault(r => string.Equals(EntityJson.Show(r.GetValueOrDefault(by)), rank, StringComparison.Ordinal)) is { } best) return best;
        return null;
    }

    /// <summary>The roots an expression of the fill reads: <c>values</c> (the record, dates as ISO text) and each row read so far under its name.</summary>
    public static Dictionary<string, object?> Roots(IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> read)
    {
        static Dictionary<string, object?> Shown(IReadOnlyDictionary<string, object?> source)
            => source.ToDictionary(x => x.Key, x => x.Value switch { DateTime d => d.ToString("s", CultureInfo.InvariantCulture), DBNull => null, _ => x.Value }, StringComparer.Ordinal);
        var roots = new Dictionary<string, object?>(StringComparer.Ordinal) { [ValuesRoot] = Shown(row) };
        foreach (var (name, found) in read) roots[name] = Shown(found);
        return roots;
    }

    /// <summary>One expression of the fill over <paramref name="roots"/>; throws <see cref="ExpressionException"/> as the expression does.</summary>
    public static object? Evaluate(string source, Dictionary<string, object?> roots, DateTime now)
        => ExpressionCompiler.Compile(source, roots.Keys).Evaluate(new ExpressionContext(roots, now));

    /// <summary>
    /// The <c>set</c> of the fill worked out into <paramref name="row"/> from the rows read (<paramref name="read"/>, by name): each field in order, a later one sees the earlier results.
    /// Null when done, else why the line cannot be written (an expression that fails, a result that does not fit its field).
    /// </summary>
    public static TranslatableText? Set(RecordType target, JsonObject spec, Dictionary<string, object?> row, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> read, string? userName, DateTime now)
    {
        foreach (var (name, node) in spec["set"] as JsonObject ?? [])
        {
            if (RecordFields.Of(target, name) is not { } field || EntityJson.Str(node) is not { } source) continue;
            object? result;
            try { result = Evaluate(source, Roots(row, read), now); }
            catch (ExpressionException ex) { return Msg($"The value of '{name}' could not be worked out: {ex.Message}", $"مقدار «{name}» به دست نیامد: {ex.Message}"); }
            var text = result switch
            {
                null => null,
                double n => n.ToString("R", CultureInfo.InvariantCulture),
                bool b => b ? "true" : "false",
                string s => s,
                _ => null,
            };
            var value = RecordValues.Convert(field, text, userName);
            if (value is EntityJson.NotConvertible) return Msg($"The value worked out for '{name}' does not fit the field.", $"مقدار به‌دست‌آمده برای «{name}» با فیلد جور نیست.");
            row[field.Name] = value;
        }
        return null;
    }

    /// <summary>The runner of one commit: it reads the rows of the profile's <c>read</c> list for a record and works out its <c>set</c>; a row read once is kept for the lines after it.</summary>
    internal sealed class Run(JsonObject spec, StagedImportEntities entities)
    {
        private static readonly IReadOnlyDictionary<string, object?> None = new Dictionary<string, object?>(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object?>>> cache = new(StringComparer.Ordinal);

        public static Run? From(JsonNode? node, StagedImportEntities entities) => node is JsonObject o ? new Run(o, entities) : null;

        /// <summary>Fills <paramref name="row"/> (the record about to be written). Null when done, else why the line cannot be written.</summary>
        public async Task<TranslatableText?> ApplyAsync(RecordType target, Dictionary<string, object?> row, string? userName, CancellationToken ct)
        {
            var now = DateTime.Now;
            var read = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.Ordinal);
            foreach (var step in (spec["read"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (EntityJson.Str(step["as"]) is not { } name || EntityJson.Str(step["entity"]) is not { } entity) continue;
                read[name] = None;
                try
                {
                    var roots = Roots(row, read);
                    object? id = null;
                    var where = new Dictionary<string, object?>(StringComparer.Ordinal);
                    var empty = false;   // a key or a where value that is empty: there is no row to read
                    if (EntityJson.Str(step["id"]) is { } idSource)
                    {
                        id = Evaluate(idSource, roots, now);
                        empty = id is null or "";
                    }
                    foreach (var (property, node) in step["where"] as JsonObject ?? [])
                    {
                        var value = EntityJson.Str(node) is { } source ? Evaluate(source, roots, now) : ExpressionValues.FromJson(node);
                        if (value is null or "") empty = true;
                        where[property] = value;
                    }
                    if (empty) continue;
                    var key = entity + "|" + EntityJson.Show(id) + "|" + string.Join("|", where.Select(w => w.Key + "=" + EntityJson.Show(w.Value)));
                    if (!cache.TryGetValue(key, out var rows))
                    {
                        if (await entities.ReadAsync(entity, id, where, ct) is not { } found)
                            return Msg($"The rows of '{entity}' cannot be read for the import.", $"ردیف‌های «{entity}» برای ایمپورت خوانده نمی‌شوند.");
                        cache[key] = rows = found;
                    }
                    var band = step["band"] as JsonObject;
                    var bandValue = band is not null && EntityJson.Str(band["value"]) is { } valueSource ? Evaluate(valueSource, roots, now) : null;
                    if (Pick(band, rows, bandValue) is { } picked) read[name] = picked;
                }
                catch (Exception ex) when (ex is ExpressionException or FormatException or InvalidCastException or OverflowException)
                {
                    return Msg($"The row '{name}' could not be read: {ex.Message}", $"ردیف «{name}» خوانده نشد: {ex.Message}");
                }
            }
            return Set(target, spec, row, read, userName, now);
        }
    }

    /// <summary>The check of the words of a band (the value itself is checked by the caller: an expression here, a step value in a read step). True when it is right.</summary>
    internal static bool CheckBand(JsonObject? band, string at, List<DefinitionFieldError> errors)
    {
        if (band is not null && !CatalogInputs.Of("import.profile.fill.band").Unknown(band).Any() && EntityJson.Str(band["value"]) is { Length: > 0 }
            && BandProperties.All(k => band[k] is null || EntityJson.Str(band[k]) is { } property && PropertyName.IsMatch(property))
            && (band["low"] is not null || band["high"] is not null) && (band["by"] is null) == (band["order"] is null)
            && (band["order"] is null || band["order"] is JsonArray { Count: > 0 } ranks && ranks.All(x => !string.IsNullOrWhiteSpace(EntityJson.Str(x))))) return true;
        errors.Add(new(at, "wrong-type", "Def_Err_Type", "band is { value, low, high, lowInclusive, highInclusive, by, order }: low or high (or both), and by with order."));
        return false;
    }

    /// <summary>The check of <c>fill</c> and of the lookup property <c>parentCode</c> in a profile, each refused at its pointer.</summary>
    public static void Validate(JsonObject p, List<DefinitionFieldError> errors)
    {
        void Bad(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        void Expr(string? source, string at, IReadOnlyCollection<string> roots)
        {
            if (string.IsNullOrWhiteSpace(source)) errors.Add(new(at, "required", "Def_Err_Required", "An expression is expected here."));
            else if (!ExpressionCompiler.TryCompile(source, out _, out var error, roots)) errors.Add(new(at, error!.Code, "Def_Err_Expression", error.Message));
        }

        if (p["lookups"] is JsonObject lookups)
            foreach (var (field, lookup) in lookups)
                if (lookup is JsonObject l && l["parentCode"] is { } parentCode)
                {
                    var at = $"/lookups/{field}/parentCode";
                    if (parentCode is not JsonObject pc || CatalogInputs.Of("import.profile.parentCode").Unknown(pc).Any()
                        || string.IsNullOrWhiteSpace(EntityJson.Str(pc["entity"])) || EntityJson.Str(pc["code"]) is not { } code || !PropertyName.IsMatch(code) || EntityJson.Str(pc["source"]) is not { } source)
                        Bad(at, "parentCode is { entity, code, source }: the entity of the parent row, its code property and the column of the profile that holds the parent's text.");
                    else
                    {
                        RecordFields.CheckNames([source], at + "/source", errors);
                        if (string.IsNullOrWhiteSpace(EntityJson.Str(l["parent"]))) errors.Add(new($"/lookups/{field}/parent", "required", "Def_Err_Required", "A lookup with parentCode names the property that holds the parent's key (parent)."));
                    }
                }

        if (p[Property] is not { } node) return;
        if (node is not JsonObject fill || CatalogInputs.Of("import.profile.fill").Unknown(fill).Any()) { Bad("/fill", "fill is { read: [ { as, entity, id | where, band } ], set: { field: expression } }."); return; }
        var names = new List<string> { ValuesRoot };
        if (fill["read"] is { } readNode)
        {
            if (readNode is not JsonArray reads || reads.Count > MaxReads) Bad("/fill/read", $"read is a list of at most {MaxReads} rows to read.");
            else
                for (var i = 0; i < reads.Count; i++)
                {
                    var at = $"/fill/read/{i}";
                    if (reads[i] is not JsonObject step || CatalogInputs.Of("import.profile.fill.read").Unknown(step).Any()) { Bad(at, "A read is { as, entity, id } or { as, entity, where, band }."); continue; }
                    var name = EntityJson.Str(step["as"]);
                    if (name is null || !ReadName.IsMatch(name) || names.Contains(name)) errors.Add(new(at + "/as", "invalid-name", "Def_Err_Key", "as is a new name that starts with a small letter and has letters and digits only."));
                    if (string.IsNullOrWhiteSpace(EntityJson.Str(step["entity"]))) errors.Add(new(at + "/entity", "required", "Def_Err_Required", "A read names the catalog entity it reads."));
                    if ((step["id"] is null) == (step["where"] is null)) Bad(at, "A read names the row by id or by where, one of the two.");
                    if (step["id"] is { } id) Expr(EntityJson.Str(id), at + "/id", names);
                    if (step["where"] is { } whereNode)
                    {
                        if (whereNode is not JsonObject where || where.Count == 0) Bad(at + "/where", "where maps a property of the entity to an expression or a literal.");
                        else
                            foreach (var (property, value) in where)
                            {
                                if (!PropertyName.IsMatch(property)) Bad($"{at}/where/{property}", "A where key is a property of the entity.");
                                if (EntityJson.Str(value) is { } source) Expr(source, $"{at}/where/{property}", names);
                                else if (value is not JsonValue) Bad($"{at}/where/{property}", "A where value is an expression (a text) or a literal (true, false, a number).");
                            }
                    }
                    if (step["band"] is { } bandNode)
                    {
                        if (step["where"] is null) Bad(at + "/band", "band is on a read by where.");
                        else if (CheckBand(bandNode as JsonObject, at + "/band", errors)) Expr(EntityJson.Str(bandNode["value"]), at + "/band/value", names);
                    }
                    if (name is not null && !names.Contains(name)) names.Add(name);
                }
        }
        if (fill["set"] is not JsonObject { Count: > 0 } set) { errors.Add(new("/fill/set", "required", "Def_Err_Required", "set maps a field of the record to its expression.")); return; }
        RecordFields.CheckNames(set.Select(x => x.Key), "/fill/set", errors);
        foreach (var (field, source) in set) Expr(EntityJson.Str(source), "/fill/set/" + field, names);
    }
}
