using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The pure parts of the model views (see the file comment).</summary>
public static class ModelViews
{
    /// <summary>A drop on a column no single transition leads to (the text of the task board).</summary>
    public static TranslatableText NotAllowed => EngineText("engine.onlyAllowedTransitionsAccepted");

    /// <summary>A drop on a status that more than one transition leads to: the user takes the step from the record, where each transition is its own
    /// button.</summary>
    public static TranslatableText Ambiguous => EngineText("model.moreThanOneStepLeads");

    public static TranslatableText NoSpan => EngineText("model.recordNoStartOrEnd");
    public static TranslatableText EndNotAfterStart => EngineText("model.endMustAfterStart");

    // ---- the board

    /// <summary>The single transition a drop on <paramref name="to"/> takes from the row's status (<paramref name="stored"/>; none is the initial
    /// status).</summary>
    public static (FlowTransition? Transition, TranslatableText? Refusal) Pick(ModelFlow flow, object? stored, string? to)
    {
        if (string.IsNullOrWhiteSpace(to)) return (null, NotAllowed);
        var leading = flow.Leaving(flow.Current(stored)).Where(t => string.Equals(t.To, to, StringComparison.Ordinal)).Take(2).ToList();
        return leading.Count switch
        {
            1 => (leading[0], null),
            0 => (null, NotAllowed),
            _ => (null, Ambiguous),
        };
    }

    /// <summary>The transitions the user may take on any row, decided once per transition, never per row. Empty for a type without a flow.</summary>
    public static async Task<IReadOnlySet<string>> GateAsync(IServiceProvider services, RecordModel type, ModelFlow flow, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        if (!RecordSql.IsModelKey(type.Key, out var module, out var model)) return open;
        foreach (var t in flow.Transitions.Where(t => !t.Retired))
        {
            if (t.Roles.Count > 0 && !t.Roles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase))) continue;
            // none when everyone takes steps
            if (await RecordAccess.CanWriteAsync(services, type, type.StepsByRole ? t.Permission
                : ModelOpenAccess.StepPermission(type, t.Slug, t.RequirePermission), roles, ct)) open.Add(t.Slug);
        }
        return open;
    }

    /// <summary>For each row (in order), the statuses its card may be dropped on.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Allowed(ModelFlow flow, RecordField statusField, IReadOnlySet<string> gate,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rows,
        string? userName, IReadOnlyCollection<string> roles)
    {
        var compiled = new Dictionary<string, CompiledExpression?>(StringComparer.Ordinal);
        var user = FlowUser.Of(userName, roles).Root();   // the one user root (no employee read: a board condition naming it sees null)
        var now = Clock.Now;
        var result = new List<IReadOnlyList<string>>(rows.Count);
        foreach (var row in rows)
        {
            var targets = new List<string>();
            foreach (var group in flow.Leaving(flow.Current(row.GetValueOrDefault(statusField.Name))).GroupBy(t => t.To, StringComparer.Ordinal))
            {
                if (group.Count() != 1) continue;   // two transitions to one status: the drop is refused, so it is no target
                var t = group.First();
                if (gate.Contains(t.Slug) && Holds(t, row, user, now, compiled)) targets.Add(t.To);
            }
            result.Add(targets);
        }
        return result;
    }

    private static bool Holds(FlowTransition t, IReadOnlyDictionary<string, object?> row, Dictionary<string, object?> user, DateTime now,
        Dictionary<string, CompiledExpression?> compiled)
    {
        if (t.Condition is not { Length: > 0 } condition) return true;
        if (!compiled.TryGetValue(t.Slug, out var expression))
        {
            try { expression = ExpressionCompiler.Compile(condition, SlugWorkflowShape.ConditionRoots); }
            catch (ExpressionException broken) { BrokenConditions.Told(broken); expression = null; }
            compiled[t.Slug] = expression;
        }
        if (expression is null) return false;
        try
        {
            var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["record"] = row.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal),
                ["user"] = user,
            }, now);
            return expression.EvaluateCondition(context);
        }
        catch (ExpressionException broken) { BrokenConditions.Told(broken); return false; }
    }

    // ---- the calendar

    /// <summary>For each row (in order), whether it is in conflict: another row with the same <see cref="ConflictRule.Overlap"/> value whose window overlaps
    /// its own (start before the other's end and end after the other's start).</summary>
    public static IReadOnlyList<bool> Conflicts(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, ConflictRule rule, ViewWindow window)
    {
        var flags = new bool[rows.Count];
        var candidates = new List<(int Index, string Key, DateTime Start, DateTime End)>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (Convert.ToString(row.GetValueOrDefault(rule.Overlap), CultureInfo.InvariantCulture) is not { Length: > 0 } key || rule.Excepts(row)) continue;
            var start = Time(row.GetValueOrDefault(rule.Start));
            var end = Time(row.GetValueOrDefault(rule.End));
            if (!window.Holds(start, end)) continue;
            candidates.Add((i, key, start!.Value, end!.Value));
        }
        foreach (var group in candidates.GroupBy(c => c.Key, StringComparer.Ordinal))
        {
            var list = group.ToList();
            for (var a = 0; a < list.Count; a++)
                for (var b = a + 1; b < list.Count; b++)
                    if (list[a].Start < list[b].End && list[b].Start < list[a].End) flags[list[a].Index] = flags[list[b].Index] = true;
        }
        return flags;
    }

    /// <summary>A date or time of a row: a <see cref="DateTime"/>, a <see cref="DateTimeOffset"/> (its local time) or ISO text.</summary>
    public static DateTime? Time(object? value) => value switch
    {
        DateTime d => d,
        DateTimeOffset o => o.LocalDateTime,
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) => parsed,
        _ => null,
    };

    /// <summary>A calendar day move: the dropped <paramref name="date"/> plus the old start's time of day, and the old duration, so the end moves
    /// too.</summary>
    public static ViewMove DayMove(DateTime? start, DateTime? end, DateTime date)
    {
        if (start is not { } s || end is not { } e) return ViewMove.Refused(NoSpan);
        var newStart = date.Date + s.TimeOfDay;
        return new ViewMove(newStart, newStart + (e - s), null);
    }

    /// <summary>A timeline span move: the posted start and end, refused when either is missing or the end is not after the start.</summary>
    public static ViewMove SpanMove(DateTime? start, DateTime? end)
    {
        if (start is not { } s || end is not { } e) return ViewMove.Refused(NoSpan);
        return e > s ? new ViewMove(s, e, null) : ViewMove.Refused(EndNotAfterStart);
    }

    // ---- the rows of another model that belong to a record

    /// <summary>The record <c>f.id</c> of a view's request, when it exists and the user sees it; else null.</summary>
    public static async Task<int?> OwnerIdAsync(IServiceProvider services, RecordModel type, GridRequest grid, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        return int.TryParse(grid.Filters.FirstOrDefault(f => f.Field == "id" && f.Op == "eq")?.Value, NumberStyles.None, CultureInfo.InvariantCulture,
            out var id)
            && await RecordFields.RowAsync(db, type, id, ct) is not null && await RecordRowAccess.CanSeeAsync(db, type, id, roles, userName, ct) ? id : null;
    }

    /// <summary>The parameters of the grid source <c>m.x</c> of a model as the record grid reads them, with the lookup <paramref name="paths"/> a view shows
    /// (<see cref="GridParameters"/>); a model whose grid is not a record grid is not set up.</summary>
    public static async Task<Dictionary<string, string?>> GridOfAsync(IServiceProvider services, RecordModel type, string? paths, CancellationToken ct)
    {
        var grid = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("data-source", type.Key, "core", ct);
        if (grid is null || JsonNode.Parse(grid.PayloadJson) is not JsonObject root || Str(root["provider"]) != "record"
            || root["parameters"] is not JsonObject parameters)
            throw new GridQueryException($"The grid of {type.Key} is not set up.");
        return GridParameters(parameters, paths);
    }

    /// <summary>Every row (a page at a time) of the model <paramref name="modelKey"/> whose <paramref name="ownerField"/> holds <paramref name="ownerValue"/>,
    /// read through the model's read gate and its own grid (row access, hidden fields).</summary>
    public static async Task<(RecordModel Type, List<Dictionary<string, object?>> Rows)> OwnedRowsAsync(IServiceScopeFactory scopes, IServiceProvider services,
        string? modelKey, string ownerField,
        string ownerValue, string culture, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var (owned, may) = await RecordAccess.ReadGateAsync(services, new Dictionary<string, string?> { ["model"] = modelKey }, roles, ct);
        if (owned is null) throw new GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        var parameters = await GridOfAsync(services, owned, null, ct);
        var rows = new List<Dictionary<string, object?>>();
        for (var page = 1; ; page++)
        {
            var query = new GridRequest(page, GridRequest.MaxPageSize, [], [new GridFilter(ownerField, "eq", ownerValue)], null);
            var (items, total) = await new RecordGridProvider(scopes).QueryAsync(new GridDataRequest(query, culture, roles, userName, parameters), ct);
            rows.AddRange(items.OfType<Dictionary<string, object?>>());
            if (items.Count == 0 || rows.Count >= total) return (owned, rows);
        }
    }

    /// <summary>The stored key of a row's file: the value of the model's first file field; null when it has none or it is empty.</summary>
    public static string? StoredFile(RecordModel type, IReadOnlyDictionary<string, object?> row)
        => type.Fields.FirstOrDefault(f => f.Type == "file") is { } field && row.GetValueOrDefault(field.Name) is string { Length: > 0 } key ? key : null;

    // ---- the order of the checks of view.move

    /// <summary>The checks of a <c>view.move</c> in <paramref name="mode"/> (day, span, lane), in their order. A day move reads the row before the duration,
    /// because its new end comes from the row; a lane move has no span. Empty for an unknown mode.</summary>
    public static IReadOnlyList<string> MoveSteps(string? mode) => mode switch
    {
        "span" => ["duration", "row", "deny", "write"],
        "day" => ["row", "duration", "deny", "write"],
        "lane" => ["row", "deny", "write"],
        _ => [],
    };

    /// <summary>Runs <paramref name="steps"/> in order and stops at the first refusal, which wins: the step and its refusal, or (null, null) when every step
    /// passed.</summary>
    public static async Task<(string? Step, TranslatableText? Refusal)> RunStepsAsync(IReadOnlyList<string> steps, Func<string, Task<TranslatableText?>> run)
    {
        foreach (var step in steps)
            if (await run(step) is { } refusal) return (step, refusal);
        return (null, null);
    }

    // ---- the row version, the stale check and the move of a card on the board of a workflow

    /// <summary>The column of the row version of a model table (the system column <c>row-version</c>, ModelSql.SystemColumns), which the grid never
    /// reads.</summary>
    public const string VersionColumn = "[row-version]";

    /// <summary>The row version column of <paramref name="type"/>: a model's <see cref="VersionColumn"/>, a model's <c>[RowVersion]</c>, and for a model that
    /// adopts an entity's table the column its adoption maps as <c>row-version</c> (null when it maps none: the model offers no version).</summary>
    public static string? VersionColumnOf(RecordModel type)
        => type.Adopt is not null ? ModelAdoptions.TableOf(type.Key)?.Columns.GetValueOrDefault(ModelAdoptions.VersionSlug) : VersionColumn;

    /// <summary>A card that was changed since it was loaded (the text of the model workflow's own compare-and-swap).</summary>
    public static readonly TranslatableText Stale = RefusalTexts.Stale;

    /// <summary>The version a row is sent with: its row version as hex text; null when there is none.</summary>
    public static string? Version(object? stored) => stored is byte[] { Length: > 0 } bytes ? Convert.ToHexString(bytes) : null;

    public static bool IsStale(string? posted, string? current)
        => !string.IsNullOrWhiteSpace(posted) && !string.Equals(posted.Trim(), current, StringComparison.OrdinalIgnoreCase);

    /// <summary>The row versions of the rows <paramref name="ids"/> of a model, by id (one read for a page of rows).</summary>
    public static async Task<Dictionary<int, string?>> VersionsAsync(PEMSDbContext db, RecordModel type, IReadOnlyList<int> ids, CancellationToken ct)
    {
        var versions = new Dictionary<int, string?>();
        // an adopted table without a mapped version offers none
        if (ids.Count == 0 || VersionColumnOf(type) is not { } versionColumn) return versions;
        var sql = $"SELECT {RecordSql.Column(type, "id")}, {versionColumn} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, "id")} IN "
            + $"({RecordDb.Marks(ids)});";
        foreach (var row in await RecordDb.RowsAsync(db, sql, ids.Cast<object?>().ToList(), ["id", "version"], ct))
            if (RecordLookups.Id(row.GetValueOrDefault("id")) is { } id) versions[id] = Version(row.GetValueOrDefault("version"));
        return versions;
    }

    public static async Task<ActionOutcome> WorkflowMoveAsync(IServiceProvider services, RecordModel type, ActionInvocation invocation, CancellationToken ct)
    {
        var values = invocation.Values;
        if (!int.TryParse(values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return ActionOutcome.Refused(RefusalTexts.Missing);
        var flow = await ModelFlows.ForAsync(services, type, ct);
        var field = ModelFlow.StatusField(type);
        if (flow is null || field is null) return ActionOutcome.NotSetUp;
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row
            || !await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct))
            return ActionOutcome.Refused(RefusalTexts.Gone);
        var (transition, refusal) = Pick(flow, row.GetValueOrDefault(field.Name), values.GetValueOrDefault("to")?.Trim());
        if (transition is null) return ActionOutcome.Refused(refusal ?? NotAllowed);
        var current = VersionColumnOf(type) is { } versionColumn   // an adopted table without a mapped version has none; a posted version is then stale
            ? Version(await RecordDb.ScalarAsync(db,
                $"SELECT {versionColumn} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, "id")} = @p0;", [id],
                ct))
            : null;
        if (IsStale(values.GetValueOrDefault("version"), current)) return ActionOutcome.Refused(Stale);
        return await ModelFlows.MoveAsync(services, type, id, transition.Slug, values.GetValueOrDefault("comment"), invocation, ct);
    }

    // ---- the rows of the model-view provider

    /// <summary>The parameters of the model's own grid source (<c>m.x</c>, provider <c>record</c>) for the rows of a view.</summary>
    public static Dictionary<string, string?> GridParameters(JsonObject grid, string? pathsJson)
    {
        var copy = (JsonObject)grid.DeepClone();
        if (copy["lookups"] is not JsonArray lookups) copy["lookups"] = lookups = new JsonArray();
        var named = lookups.OfType<JsonObject>().Select(l => Str(l["name"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var paths = (pathsJson is null ? null : JsonNode.Parse(pathsJson)) as JsonArray ?? [];
        foreach (var path in paths.Select(Str).OfType<string>())
        {
            var steps = path.Split('.');
            if (steps.Length != 2 || !Slug.IsValid(steps[0]) || !Slug.IsValid(steps[1]) || !named.Add(path)) continue;
            lookups.Add(new JsonObject { ["name"] = path, ["field"] = steps[0], ["label"] = steps[1] });
        }
        return copy.ToDictionary(p => p.Key, p => AsText(p.Value), StringComparer.Ordinal);
    }

    /// <summary>The flags of each row (in order) as data-view reads them. Null when the view names no flags.</summary>
    public static IReadOnlyList<IReadOnlyList<string>>? Flags(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, JsonObject? flags, JsonObject? window,
        DateTime today)
    {
        if (flags is null) return null;
        var marks = rows.Select(_ => new List<string>()).ToList();
        if (Str(flags["overdue"]) is { } overdue)
            for (var i = 0; i < rows.Count; i++)
                if (rows[i].GetValueOrDefault(overdue) is true) marks[i].Add("overdue");
        if (ConflictRule.Parse(flags["conflict"] as JsonObject) is { } rule && ViewWindow.Parse(Str(window?["from"]), Str(window?["to"]), today) is { } span)
        {
            var conflicts = Conflicts(rows, rule, span);
            for (var i = 0; i < rows.Count; i++)
                if (conflicts[i]) marks[i].Add("conflict");
        }
        return marks;
    }
}
