using System.Globalization;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Numbering;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, P11): the composed numbers of a record (<see cref="NumberTokens"/>). The engine reads the paths of a pattern from the record (an own field, or a field of the row a
/// lookup points to: a model's field, or a readable property of a platform entity), asks the platform counter (<see cref="INumberingService.GetNextValueAsync"/>, the counters the product
/// already keeps, so a number never repeats after a cut-over) and the code-list matchers of the module settings (<see cref="ICodeListMatcher"/>), and composes the text. Used for a model's numbered field whose pattern has no
/// <c>{seq:N}</c> (worked out before the insert) and by the handler <c>record.number</c>.
/// </summary>
public static class RecordNumbers
{
    /// <summary>True for a pattern the composer works out whole: a token pattern without a closing <c>{seq:N}</c> (that one keeps the insert's own counter by prefix).</summary>
    public static bool IsComposed(string? pattern)
        => pattern is not null && !RecordNumbering.ModelPattern.IsMatch(pattern) && NumberTokens.Parse(pattern, out _) is { } parts && parts.All(p => p.Kind != "seq");

    /// <summary>The definition check of a pattern against the fields of its model (<paramref name="fieldType"/>: the type of an own field, null when there is none): every path starts with an own field, a dotted one with a lookup.</summary>
    public static string? Problem(string? pattern, Func<string, string?> fieldType, bool withId)
    {
        if (NumberTokens.Parse(pattern, out var error) is not { } parts) return error;
        if (parts.Any(p => p.Kind == "seq")) return "A composed pattern has no {seq:N}; use {counter:Type:scope} for a kept counter.";
        if (!withId && (parts.Any(p => p.Kind == "id") || parts.Any(p => p.Kind == "counter" && p.Scope!.Any(s => s.Kind == "id")))) return "{id} is the id of an existing record: a new record has none yet.";
        foreach (var path in NumberTokens.Paths(parts))
        {
            var segments = path.Split('.');
            if (fieldType(segments[0]) is not { } type) return $"'{segments[0]}' of '{path}' is not a field of the model.";
            if (segments.Length == 2 && type != "lookup") return $"'{segments[0]}' of '{path}' is not a lookup, so it has no row to read '{segments[1]}' from.";
        }
        return null;
    }

    /// <summary>The text of each path of <paramref name="parts"/> for <paramref name="row"/> (empty when there is none). A lookup's row is read once.</summary>
    internal static async Task<Dictionary<string, string>> ValuesAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> row, IReadOnlyList<NumberPart> parts, CancellationToken ct)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var paths = NumberTokens.Paths(parts);
        foreach (var path in paths.Where(p => !p.Contains('.'))) values[path] = EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(path))).Trim();
        foreach (var group in paths.Where(p => p.Contains('.')).GroupBy(p => p.Split('.')[0], StringComparer.Ordinal))
        {
            var lookup = type.Field(group.Key);
            var names = group.Select(p => p.Split('.')[1]).ToList();
            IReadOnlyDictionary<string, object?>? target = null;
            if (lookup?.Type == "lookup" && RecordLookups.Id(row.GetValueOrDefault(group.Key)) is { } id)
            {
                if (names.All(n => n == RecordNumbering.IdToken)) target = new Dictionary<string, object?> { [RecordNumbering.IdToken] = id };
                else if (RecordEntityLookups.EntityName(lookup.Target) is { } entityName)
                    // a number is worked out by the engine for the record, not shown to a reader: the catalog says what may be read (a readable property), the writer's own rights are not asked
                    target = (await RecordEntityLookups.ValuesAsync(services, entityName, names.Where(n => n != RecordNumbering.IdToken).ToList(), [id], [], ct, byModel: true))?.GetValueOrDefault(id);
                else if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(lookup.Target, ct) is { } model && names.All(n => n == RecordNumbering.IdToken || RecordFields.Of(model, n) is not null))
                    target = await RecordFields.RowAsync(db, model, id, ct);
                if (target is not null && !target.ContainsKey(RecordNumbering.IdToken)) target = new Dictionary<string, object?>(target) { [RecordNumbering.IdToken] = id };
            }
            foreach (var name in names) values[group.Key + "." + name] = EntityJson.Show(RecordValues.Shown(target?.GetValueOrDefault(name))).Trim();
        }
        return values;
    }

    /// <summary>
    /// The number of <paramref name="row"/> by <paramref name="pattern"/>, or the refusal: a path of <paramref name="require"/> (path to its text) that is empty answers its text, in the order
    /// the definition lists them; a code no matcher finds and a counter that cannot be read refuse too. Counters are asked last, so a refused number uses none.
    /// </summary>
    internal static async Task<(string? Number, TranslatableText? Refusal)> ComposeAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> row, string pattern,
        JsonObject? require, CancellationToken ct, string? userName = null, string? field = null, int? self = null)
    {
        try { return await ComposedAsync(services, db, type, row, pattern, require, ct, userName, field, self); }
        catch (PEMS.Application.Grids.GridQueryException) { return (null, NotSetUp); }   // a property the catalog does not let a lookup read
    }

    /// <summary>
    /// SCRUM-1250 (wave 2f): the text of a <c>{user:department.Code}</c> part: the property of the department of the employee of <paramref name="userName"/>, made a code (<see cref="NumberTokens.UserCode"/>);
    /// the part's fallback when the user has no employee, no department or no text; null (the number is refused) when there is no fallback either.
    /// </summary>
    internal static async Task<string?> UserCodeAsync(IServiceProvider services, PEMSDbContext db, NumberPart part, string? userName, CancellationToken ct, IReadOnlyDictionary<string, object?>? row = null)
    {
        string? raw = null;
        var (property, named) = NumberTokens.UserPath(part.Text);
        var department = named is null ? null : RecordLookups.Id(row?.GetValueOrDefault(named));   // SCRUM-1080: the record's own department first
        if (department is null && await ModelFlowActors.EmployeeOfAsync(db, userName, ct) is { } employee)
            department = await db.Employees.Where(e => e.EmployeeId == employee).Select(e => (int?)e.DepartmentId).FirstOrDefaultAsync(ct);
        if (department is { } of)
        {
            raw = (await RecordEntityLookups.ValuesAsync(services, "Department", [property], [of], [], ct, byModel: true))?.GetValueOrDefault(of)?.GetValueOrDefault(property) is { } value ? EntityJson.Show(value) : null;
        }
        return NumberTokens.UserCode(raw, part.Mode);
    }

    private static async Task<(string? Number, TranslatableText? Refusal)> ComposedAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> row, string pattern,
        JsonObject? require, CancellationToken ct, string? userName, string? field, int? self)
    {
        if (NumberTokens.Parse(pattern, out _) is not { } parts) return (null, NotSetUp);
        var values = await ValuesAsync(services, db, type, row, parts, ct);
        var requiredPaths = (require ?? []).Select(r => r.Key).ToList();
        var unread = requiredPaths.Where(p => !values.ContainsKey(p)).ToList();
        if (unread.Count > 0)   // a required path the pattern itself does not read (a lookup that must be set: "mr")
            foreach (var (path, value) in await ValuesAsync(services, db, type, row, unread.Select(p => new NumberPart("field", p)).ToList(), ct)) values[path] = value;
        foreach (var (path, text) in require ?? [])
            if (values.GetValueOrDefault(path) is null or "") return (null, text?.Deserialize<TranslatableText>(PemsJson.Options) ?? Empty(path));

        var resolved = new Dictionary<NumberPart, string>();
        var matcher = services.GetService<ICodeListMatcher>();
        foreach (var part in parts.Where(p => p.Kind == "code"))
        {
            if (matcher is null || !await matcher.IsDefinedAsync(part.Text, ct)) return (null, NotSetUp);
            var raw = part.Mode!.Split('|').Select(path => values.GetValueOrDefault(path)).FirstOrDefault(v => !string.IsNullOrEmpty(v));   // the first path that has a value
            if (await matcher.MatchAsync(part.Text, raw, ct) is not { Code.Length: > 0 } match)
            {
                if (part.Else is { } fallback) { resolved[part] = NumberTokens.Letters(raw, part.Width, fallback); continue; }   // SCRUM-1118: the first letters of the text itself
                return (null, TranslatableText.Of(("en", $"No code of the list '{part.Text}' fits '{raw}'."), ("fa", $"هیچ کدی از فهرست «{part.Text}» با «{raw}» جور نیست.")));
            }
            resolved[part] = match.Code;
        }
        foreach (var part in NumberTokens.UserParts(parts))   // SCRUM-1250 (wave 2f): the code of the user's department, whole pattern and counter scopes
            if (await UserCodeAsync(services, db, part, userName, ct, row) is { } userCode) resolved[part] = userCode;
            else return (null, NotSetUp);
        foreach (var part in parts.Where(p => p.Kind == "random"))   // SCRUM-1374: from the generator of the system for keys, so a printed code cannot be guessed from another one
            resolved[part] = System.Security.Cryptography.RandomNumberGenerator.GetString(NumberTokens.RandomAlphabet, part.Width);
        var id = row.GetValueOrDefault("id") is { } rowId ? EntityJson.Show(rowId) : null;
        foreach (var part in parts.Where(p => p.Kind == "field" && p.Mode is null && p.Else is null))   // a plain field part is never empty in a number (as the lookup tokens of an insert)
            if (values.GetValueOrDefault(part.Text) is null or "") return (null, Empty(part.Text));
        var counterParts = parts.Where(p => p.Kind == "counter").ToList();
        var scopes = new Dictionary<NumberPart, string>();
        foreach (var part in counterParts)
        {
            var scope = NumberTokens.Compose(part.Scope!, DateTime.Now, id, p => values.GetValueOrDefault(p), p => resolved.GetValueOrDefault(p));
            if (scope.Length == 0) return (null, NotSetUp);
            scopes[part] = scope;
        }
        if (counterParts.Count > 0 && services.GetService<INumberingService>() is null) return (null, NotSetUp);
        var raised = false;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            foreach (var part in counterParts)
            {
                var counters = services.GetRequiredService<INumberingService>();
                try { resolved[part] = NumberTokens.Counter(part, await counters.GetNextValueAsync(part.Text, scopes[part])); }
                catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or FormatException) { return (null, NotSetUp); }
            }
            var number = NumberTokens.Compose(parts, DateTime.Now, id, p => values.GetValueOrDefault(p), p => resolved.GetValueOrDefault(p));
            // SCRUM-1250: a number typed by hand or made outside the counter may be taken in the numbered field (its unique scope): the counters are lifted once to the highest number there is, then the next one is taken
            if (field is null || counterParts.Count == 0 || !await TakenAsync(db, type, field, number, self, userName, ct)) return (number, null);
            if (raised) continue;
            raised = true;
            var lifting = services.GetRequiredService<INumberingService>();
            foreach (var part in counterParts)
                await lifting.RaiseValueAsync(part.Text, scopes[part], await ExistingMaxAsync(db, type, field, parts, part, DateTime.Now, id, values, resolved, ct));
        }
        return (null, NotSetUp);
    }

    private const int MaxSchemeSkips = 500;

    /// <summary>
    /// SCRUM-1069: the next number of the administrator's active scheme of the document type <paramref name="scheme"/> that no other row has in <paramref name="field"/>; null when there is no
    /// active scheme (<see cref="INumberingService.ResolveNumberAsync"/> then answers the typed number, here none).
    /// </summary>
    internal static async Task<string?> OfSchemeAsync(IServiceProvider services, PEMSDbContext db, RecordType type, string scheme, string field, int self, string? userName, CancellationToken ct)
    {
        if (services.GetService<INumberingService>() is not { } numbering) return null;
        return await NextFreeAsync(() => numbering.ResolveNumberAsync(scheme, null), number => TakenAsync(db, type, field, number, self, userName, ct));
    }

    /// <summary>The first number <paramref name="next"/> gives that is not taken; null when it gives none.</summary>
    internal static async Task<string?> NextFreeAsync(Func<Task<string>> next, Func<string, Task<bool>> taken)
    {
        for (var attempt = 0; attempt < MaxSchemeSkips; attempt++)
        {
            var number = await next();
            if (string.IsNullOrEmpty(number)) return null;
            if (!await taken(number)) return number;
        }
        return null;
    }

    /// <summary>True when another row already has <paramref name="number"/> in the numbered field: the field's own unique rule and the rules of the model on that field alone (with their <c>where</c>), or the whole table when none is declared.</summary>
    internal static async Task<bool> TakenAsync(PEMSDbContext db, RecordType type, string field, string number, int? self, string? userName, CancellationToken ct)
    {
        var rules = (type.UniqueRules ?? []).Where(u => EntityJson.Names(u["fields"]) is [var only] && only == field).Select(u => u["where"] as JsonObject).ToList();
        if (rules.Count == 0) rules.Add(null);
        foreach (var where in rules)
        {
            var (sql, parameters) = RecordWrites.UniqueSql(type, [field], [number], where, self, userName);
            if (Convert.ToInt32(await RecordDb.ScalarAsync(db, sql, parameters, ct), CultureInfo.InvariantCulture) == 1) return true;
        }
        return false;
    }

    /// <summary>The highest counter value inside the numbers the numbered field already holds: the pattern's text around <paramref name="counter"/> is fixed, the counter's place is read as digits.</summary>
    private static async Task<int> ExistingMaxAsync(PEMSDbContext db, RecordType type, string field, IReadOnlyList<NumberPart> parts, NumberPart counter, DateTime now, string? id,
        IReadOnlyDictionary<string, string?> values, IReadOnlyDictionary<NumberPart, string> resolved, CancellationToken ct)
    {
        var shape = NumberTokens.Compose(parts, now, id, p => values.GetValueOrDefault(p), p => p == counter ? NumberTokens.CounterMark : resolved.GetValueOrDefault(p));
        var column = RecordSql.Column(type, field);
        var rows = await RecordDb.RowsAsync(db, $"SELECT {column} FROM {RecordSql.Quoted(type.Key)} WHERE {column} LIKE @p0", [NumberTokens.CounterLike(shape)], [field], ct);
        return NumberTokens.CounterMax(shape, rows.Select(r => r.GetValueOrDefault(field) as string));
    }

    private static TranslatableText NotSetUp => TranslatableText.Of(("en", "The number is not set up."), ("fa", "شماره‌گذاری درست تنظیم نشده است."));
    private static TranslatableText Empty(string path) => TranslatableText.Of(("en", $"The number needs a value of '{path}', which is empty."), ("fa", $"شماره به مقدارِ «{path}» نیاز دارد که خالی است."));
}

/// <summary>
/// SCRUM-1250 (wave 2, P11): works out a number for one existing record and writes it:
/// <c>{ "kind": "handler", "handler": "record.number", "parameters": { "recordType": "shop.order", "into": ["document-number"], "pattern": "{field:project.PlantCode}-{code:discipline}-{tail:mr.MRNumber:4:digits}-{counter:OrderDoc:Order:{id}:3}-{field:revision-no:int}",
/// "require": { "mr": { "fa": "...", "en": "..." } } } }</c>. The number goes into every field of <c>into</c> (one audit row) and is answered as <c>number</c> for the success text.
/// <c>require</c> maps a path to the refusal shown when it is empty, asked in its order before any counter is used. <c>"scheme": "Order"</c> (SCRUM-1069): while the administrator has an active
/// numbering scheme of that document type the number is the next one of the scheme (one already taken in the field is passed over), otherwise the pattern makes it. Gate: the model's edit right and row access, as an edit.
/// </summary>
public sealed class RecordNumberAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, "record.number")
{
    public const int MaxInto = 5, MaxRequire = 20;
    protected override string? PermissionOf(RecordType t) => t.EditPermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (parameters is null) return errors;
        var into = EntityJson.Names(parameters["into"]);
        if (parameters["into"] is not JsonArray || into.Count is 0 or > MaxInto || into.Any(n => !RecordSql.IsName(n)) || into.Distinct(StringComparer.Ordinal).Count() != into.Count)
            errors.Add(new("/into", "required", "Def_Err_Required", $"into is the list of 1 to {MaxInto} text fields the number is written into."));
        if (NumberTokens.Check(EntityJson.Str(parameters["pattern"])) is { } problem) errors.Add(new("/pattern", "invalid-pattern", "Def_Err_Pattern", problem));
        else if (NumberTokens.Parse(EntityJson.Str(parameters["pattern"]), out _)!.Any(p => p.Kind == "seq")) errors.Add(new("/pattern", "invalid-pattern", "Def_Err_Pattern", "The pattern of record.number has no {seq:N}; use {counter:Type:scope} for a kept counter."));
        if (parameters["scheme"] is { } scheme && !IsScheme(EntityJson.Str(scheme))) errors.Add(new("/scheme", "wrong-type", "Def_Err_Type", "scheme is the document type of the administrator's numbering scheme (letters, digits, '.', '-' and '_')."));
        if (parameters["require"] is { } require && (require is not JsonObject map || map.Count is 0 or > MaxRequire || map.Any(r => !NumberTokens.IsPath(r.Key) || !KindChecks.IsText(r.Value))))
            errors.Add(new("/require", "wrong-type", "Def_Err_Type", $"require maps 1 to {MaxRequire} paths (a field, or lookup.field) to the text shown when it is empty (fa and en)."));
        return errors;
    }

    private static bool IsScheme(string? type) => type is { Length: > 0 and <= 100 } && type.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var into = EntityJson.Names(p["into"]);
        var pattern = EntityJson.Str(p["pattern"]);
        if (into.Count == 0 || into.Any(n => type.Field(n) is not { Type: "text" }) || RecordNumbers.Problem(pattern, n => type.Field(n)?.Type, withId: true) is not null) return NotSetUp();
        if (into.Any(n => !type.Field(n)!.CanWrite(invocation.Roles))) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
        if (RecordWrites.ReadOnly(type) is { } readOnly) return readOnly;
        if (Id(invocation) is not { } id || await RecordFields.RowAsync(db, type, id, ct) is not { } current) return type.NotFound();
        if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return type.NotFound();
        if (await RefusalTexts.DeniedAsync(services, db, type, p["deny"], current, invocation, ct) is { } denied) return ActionOutcome.Refused(denied);
        current["id"] = id;
        // the counter and the write are one unit: a number that is not written uses no counter value
        return await RecordTransaction.RunAsync(db, async () =>
        {
            var scheme = EntityJson.Str(p["scheme"]);
            var number = IsScheme(scheme) ? await RecordNumbers.OfSchemeAsync(services, db, type, scheme!, into[0], id, invocation.UserName, ct) : null;
            TranslatableText? refusal = null;
            if (number is null) (number, refusal) = await RecordNumbers.ComposeAsync(services, db, type, current, pattern!, p["require"] as JsonObject, ct, invocation.UserName, into[0], id);
            if (refusal is not null || number is null) return ActionOutcome.Refused(refusal ?? Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
            if (into.Select(n => type.Field(n)!.MaxLength).Any(max => max is { } limit && number.Length > limit))
                return ActionOutcome.Refused(Msg($"The number '{number}' is longer than its field allows.", $"شماره‌ی «{number}» از اندازه‌ی فیلد بلندتر است."));
            var changes = into.ToDictionary(n => n, _ => (object?)number, StringComparer.Ordinal);
            var parameters = new List<object?> { PEMS.Application.Common.ActorName.Resolve(invocation.UserName), id, number };
            await RecordAudit.UpdateAsync(db, type, string.Join(", ", into.Select(n => RecordSql.Column(type, n) + " = @p2")) + ModelAdoptions.Stamp(type, "@p0"), $"{RecordSql.Sys(type, "id")} = @p1", parameters, changes, invocation.UserName, ct);
            return ActionOutcome.Done(returned: new Dictionary<string, string?> { ["number"] = number });
        }, ct);
    }
}
