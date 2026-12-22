using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P17): a flow whose statuses and transitions are rows (a workflow per scope).
//   "rows": { "scope": "work-space",                                  the record's field that names the scope; empty = the flow's fixed statuses and transitions
//             "statuses":    { "model": "m.status", "match": { "work-space": "work-space" }, "title": "name", "active": "is-active", "order": "sort-order",
//                              "initial": { "category": "ToDo" }, "final": { "category": "Done" } },
//             "transitions": { "model": "m.transition", "match": { "work-space": "work-space" }, "from": "from-status", "to": "to-status" },
//             "field": "work-item-status",                            the record's lookup that stores the status row
//             "mirror": { "field": "status", "by": "category", "values": { "ToDo": "Pending", "Done": "Completed" } },   a text written with the move, from a field of the status row
//             "onFinal": [ { "kind": "set-field", "field": "completed-date", "value": "now" } ], "onReopen": [ { "kind": "set-field", "field": "completed-date", "value": null } ],
//             "gate": "transition" }                                  the row gate (P19) every step needs
// A record with a scope gets a flow built from the rows of that scope (status slug s<id>, transition slug s<from>-s<to>, a status row that is not active is retired); everything the
// caller does with a flow (the allowed steps, the history) reads that flow. The move writes the status row, the mirror and the onFinal / onReopen fields in one UPDATE, only from the
// status that was read. Such a flow has no vote, responsible status, timer or legacy cut-over, and its records get no task (they are not approvals).

/// <summary>One status row of a scope, as the flow reads it.</summary>
public sealed record FlowStatusRow(int Id, string? Title, bool Active, IReadOnlyDictionary<string, object?> Values);

public static class ModelFlowRows
{
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "scope", "statuses", "transitions", "field", "mirror", "onFinal", "onReopen", "gate", "notify", "resolve" };
    private static readonly HashSet<string> StatusProperties = new(StringComparer.Ordinal) { "model", "match", "title", "active", "order", "initial", "final" };
    private static readonly HashSet<string> TransitionProperties = new(StringComparer.Ordinal) { "model", "match", "from", "to" };
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    public static readonly TranslatableText NotAvailable = Msg("This step is not available at the record's current status.", "این گام در وضعیت فعلی رکورد در دسترس نیست.");
    public static readonly TranslatableText NoInitial = Msg("The scope has no active initial status.", "این دامنه وضعیت آغازین فعال ندارد.");

    public static string StatusSlug(int id) => "s" + id.ToString(CultureInfo.InvariantCulture);
    public static string TransitionSlug(int from, int to) => StatusSlug(from) + "-" + StatusSlug(to);
    /// <summary>The status row id of a status slug of a rows-driven flow (<c>s12</c>), or of the posted id itself (<c>12</c>).</summary>
    public static int? StatusId(string? slugOrId)
        => int.TryParse(slugOrId is { Length: > 1 } s && s[0] == 's' ? s[1..] : slugOrId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    /// <summary>The definition check of <c>rows</c> (the shape; the models and fields are resolved at the run, a wrong one is "not set up").</summary>
    public static void Check(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root["rows"] is not { } node) return;
        void Bad(string at, string message) => errors.Add(new("/rows" + at, "wrong-type", "Def_Err_Type", message));
        if (node is not JsonObject rows) { Bad("", "rows is { scope, statuses, transitions, field, mirror, onFinal, onReopen, gate }."); return; }
        foreach (var p in rows) if (!Properties.Contains(p.Key)) errors.Add(new("/rows/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of rows."));
        foreach (var name in new[] { "scope", "field" }) if (!RecordSql.IsName(EntityJson.Str(rows[name]))) Bad("/" + name, name + " is the slug of a field of the model.");
        static bool Match(JsonNode? n) => n is JsonObject { Count: > 0 } m && m.All(e => RecordSql.IsName(e.Key) && RecordSql.IsName(EntityJson.Str(e.Value)));
        static bool Pick(JsonNode? n) => n is JsonObject { Count: > 0 } m && m.All(e => RecordSql.IsName(e.Key) && e.Value is JsonValue);
        if (rows["statuses"] is not JsonObject st) Bad("/statuses", "statuses is { model, match, title, active, order, initial, final }.");
        else
        {
            foreach (var p in st) if (!StatusProperties.Contains(p.Key)) errors.Add(new("/rows/statuses/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of statuses."));
            if (!RecordSql.IsModelKey(EntityJson.Str(st["model"]), out _, out _)) Bad("/statuses/model", "model is the address of the model of the status rows.");
            if (!Match(st["match"])) Bad("/statuses/match", "match is { field of the status row: field of the record }.");
            if (!RecordSql.IsName(EntityJson.Str(st["title"]))) Bad("/statuses/title", "title is the field with the title of a status row.");
            foreach (var name in new[] { "active", "order" }) if (st[name] is { } f && !RecordSql.IsName(EntityJson.Str(f))) Bad("/statuses/" + name, name + " is the slug of a field of the status row.");
            if (!Pick(st["initial"])) Bad("/statuses/initial", "initial is { field: value }: the rows a new record may start in (the first active one by order).");
            if (st["final"] is { } final && !Pick(final)) Bad("/statuses/final", "final is { field: value }: the rows that close a record.");
        }
        if (rows["transitions"] is not JsonObject tr) Bad("/transitions", "transitions is { model, match, from, to }.");
        else
        {
            foreach (var p in tr) if (!TransitionProperties.Contains(p.Key)) errors.Add(new("/rows/transitions/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of transitions."));
            if (!RecordSql.IsModelKey(EntityJson.Str(tr["model"]), out _, out _)) Bad("/transitions/model", "model is the address of the model of the transition rows.");
            if (!Match(tr["match"])) Bad("/transitions/match", "match is { field of the transition row: field of the record }.");
            foreach (var name in new[] { "from", "to" }) if (!RecordSql.IsName(EntityJson.Str(tr[name]))) Bad("/transitions/" + name, name + " is the lookup of the transition row to a status row.");
        }
        if (rows["mirror"] is { } mirror && (mirror is not JsonObject mo || mo.Count != 3 || !RecordSql.IsName(EntityJson.Str(mo["field"])) || !RecordSql.IsName(EntityJson.Str(mo["by"]))
            || mo["values"] is not JsonObject { Count: > 0 } mv || mv.Any(e => EntityJson.Str(e.Value) is not { Length: > 0 })))
            Bad("/mirror", "mirror is { field, by, values }: the record's text field, the status row's field and the text for each of its values.");
        if (rows["notify"] is { } told && (told is not JsonArray { Count: > 0 and <= 5 } toldList || toldList.Any(e => e is not JsonObject o || EntityJson.Str(o["kind"]) != "notify")))
            Bad("/notify", "notify lists notify effects (to, exceptActor, when, title, text, link) told after each step.");
        if (rows["resolve"] is { } resolve && !RecordNotify.CheckTypes(resolve)) Bad("/resolve", "resolve is a list of 1 to 5 related types of notifications marked as resolved when a step closes the record.");
        foreach (var name in new[] { "onFinal", "onReopen" })
            if (rows[name] is { } list && (list is not JsonArray effects || effects.Any(e => e is not JsonObject o || EntityJson.Str(o["kind"]) != "set-field" || !RecordSql.IsName(EntityJson.Str(o["field"]))
                || o.Any(p => p.Key is not ("kind" or "field" or "value")) || (o["value"] is not null && o["value"] is not JsonValue))))
                Bad("/" + name, name + " lists set-field effects: { kind: set-field, field, value } (now, user, a value, or null to clear).");
        if (rows["gate"] is { } gate && !RecordSql.IsName(EntityJson.Str(gate))) Bad("/gate", "gate is the name of a row gate of the model.");
        // a rows-driven flow is plain: no vote, responsible status, timer or cut-over
        if (root["timers"] is not null) errors.Add(new("/timers", "not-allowed", "Def_Err_NotAllowed", "A flow with rows has no timers."));
        if (root["legacy"] is not null) errors.Add(new("/legacy", "not-allowed", "Def_Err_NotAllowed", "A flow with rows has no legacy cut-over."));
        var i = 0;
        foreach (var s in (root["statuses"] as JsonArray ?? []).OfType<JsonObject>())
        {
            foreach (var name in new[] { "vote", "responsible" })
                if (s[name] is not null) errors.Add(new($"/statuses/{i}/{name}", "not-allowed", "Def_Err_NotAllowed", $"A flow with rows has no {name}."));
            i++;
        }
    }

    /// <summary>The rows part that drives <paramref name="row"/>: the flow has one and the record's scope field is not empty; null = the flow's fixed statuses.</summary>
    public static JsonObject? Of(ModelFlow flow, IReadOnlyDictionary<string, object?> row)
        => flow.Rows is { } rows && RecordValues.Shown(row.GetValueOrDefault(EntityJson.Str(rows["scope"]) ?? "")) is not (null or "") ? rows : null;

    private static bool Matches(JsonObject? pick, IReadOnlyDictionary<string, object?> values)
        => pick is { Count: > 0 } && pick.All(e => string.Equals(EntityJson.Show(RecordValues.Shown(values.GetValueOrDefault(e.Key))), EntityJson.Str(e.Value) ?? e.Value?.ToJsonString(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The flow of one scope from its rows (given in order): one status per row (<c>s&lt;id&gt;</c>; initial = the first active row that matches <c>initial</c>; final = matches
    /// <c>final</c>; retired = not active), one transition per pair of known statuses (<c>s&lt;from&gt;-s&lt;to&gt;</c>, titled as its target). Pure, so it is tested without a database.
    /// </summary>
    public static ModelFlow Build(ModelFlow flow, JsonObject rows, IReadOnlyList<FlowStatusRow> statusRows, IEnumerable<(int From, int To)> pairs)
    {
        var spec = rows["statuses"] as JsonObject;
        var initial = statusRows.FirstOrDefault(s => s.Active && Matches(spec?["initial"] as JsonObject, s.Values))?.Id;
        var statuses = statusRows.Select(s => new FlowStatus(StatusSlug(s.Id), s.Title, s.Title, s.Id == initial, Matches(spec?["final"] as JsonObject, s.Values), !s.Active)).ToList();
        var known = statusRows.ToDictionary(s => s.Id);
        var transitions = pairs.Distinct().Where(p => p.From != p.To && known.ContainsKey(p.From) && known.ContainsKey(p.To))
            .Select(p => new FlowTransition(TransitionSlug(p.From, p.To), known[p.To].Title, known[p.To].Title, [StatusSlug(p.From)], StatusSlug(p.To), [], null, [], false) { Inbox = false }).ToList();
        return new ModelFlow(flow.ModelKey, flow.Slug, statuses, transitions) { Rows = rows, Resolved = true };
    }

    /// <summary>The status a rows-driven record is in, as its flow names it: the stored status row, else the initial one.</summary>
    public static string? Current(ModelFlow resolved, JsonObject rows, IReadOnlyDictionary<string, object?> row)
        => RecordLookups.Id(row.GetValueOrDefault(EntityJson.Str(rows["field"]) ?? "")) is { } id ? StatusSlug(id) : resolved.Initial?.Slug;

    /// <summary>
    /// What a move from <paramref name="from"/> to <paramref name="to"/> writes on the record: the status row, the mirror text of its <c>by</c> value (when one is mapped), the
    /// <c>onFinal</c> fields when it closes the record and the <c>onReopen</c> fields when it opens a closed one. Null when a field or a value does not fit (not set up). Pure.
    /// </summary>
    public static Dictionary<string, object?>? Changes(RecordType type, JsonObject rows, ModelFlow resolved, FlowStatusRow? from, FlowStatusRow to, string? userName)
    {
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (type.Field(EntityJson.Str(rows["field"])) is not { } field) return null;
        changes[field.Name] = to.Id;
        if (rows["mirror"] is JsonObject mirror)
        {
            if (type.Field(EntityJson.Str(mirror["field"])) is not { } mirrored) return null;
            var by = EntityJson.Show(RecordValues.Shown(to.Values.GetValueOrDefault(EntityJson.Str(mirror["by"]) ?? "")));
            if ((mirror["values"] as JsonObject)?.FirstOrDefault(v => string.Equals(v.Key, by, StringComparison.OrdinalIgnoreCase)).Value is { } text) changes[mirrored.Name] = EntityJson.Str(text);
        }
        bool Final(FlowStatusRow? s) => s is not null && resolved.Status(StatusSlug(s.Id)) is { Final: true };
        var effects = Final(to) && !Final(from) ? rows["onFinal"] : !Final(to) && Final(from) ? rows["onReopen"] : null;
        foreach (var effect in (effects as JsonArray ?? []).OfType<JsonObject>())
        {
            if (type.Field(EntityJson.Str(effect["field"])) is not { } target || target.Name == field.Name || target.Rollup is not null) return null;
            var text = effect["value"] is null ? null : EntityJson.Str(effect["value"]) ?? effect["value"]!.ToJsonString();
            text = (text, target.Type) switch { ("now", "date" or "datetime") => "$now", ("user", "user" or "text") => "$user", _ => text };
            var value = RecordValues.Convert(target, text, userName);
            if (value is EntityJson.NotConvertible) return null;
            changes[target.Name] = value;
        }
        return changes;
    }

    /// <summary>The select of the rows of one scope of <paramref name="model"/>: the fields <paramref name="names"/> where every <c>match</c> field equals the record's value; null when a field is unknown or a value is empty.</summary>
    public static (string Sql, List<object?> Parameters)? ScopeSql(RecordType model, JsonObject? match, IReadOnlyDictionary<string, object?> record, IReadOnlyList<string> names, string? order)
    {
        if (names.Any(n => RecordFields.Of(model, n) is null) || (order is not null && RecordFields.Of(model, order) is null)) return null;
        var parameters = new List<object?>();
        var filter = new RecordFilter(model, parameters);
        foreach (var (theirs, own) in match ?? [])
        {
            if (RecordFields.Of(model, theirs) is null || RecordValues.Shown(record.GetValueOrDefault(EntityJson.Str(own) ?? "")) is not { } value || value is "") return null;
            filter.Add($"{RecordSql.Column(model, theirs)} = {filter.Param(value)}");
        }
        var key = RecordSql.Sys(model, "id");
        var columns = string.Join(", ", new[] { key }.Concat(names.Select(n => RecordSql.Column(model, n))));
        return ($"SELECT {columns} FROM {RecordSql.Quoted(model.Key)}{filter.Sql} ORDER BY {(order is null ? "" : RecordSql.Column(model, order) + ", ")}{key};", parameters);
    }

    /// <summary>The flow of the record's scope and its status rows by id; null when the rows part is not set up (a model or a field is unknown).</summary>
    public static async Task<(ModelFlow Flow, IReadOnlyDictionary<int, FlowStatusRow> Statuses)?> ResolveAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, JsonObject rows,
        IReadOnlyDictionary<string, object?> row, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        if (rows["statuses"] is not JsonObject st || rows["transitions"] is not JsonObject tr || await registry.GetAsync(EntityJson.Str(st["model"]), ct) is not { } statusModel
            || await registry.GetAsync(EntityJson.Str(tr["model"]), ct) is not { } transitionModel) return null;
        var title = EntityJson.Str(st["title"]) ?? "";
        var active = EntityJson.Str(st["active"]);
        var names = new[] { title, active }.Concat((st["initial"] as JsonObject ?? []).Select(e => e.Key)).Concat((st["final"] as JsonObject ?? []).Select(e => e.Key))
            .Append(EntityJson.Str(rows["mirror"]?["by"])).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (ScopeSql(statusModel, st["match"] as JsonObject, row, names, EntityJson.Str(st["order"])) is not { } statusSql
            || ScopeSql(transitionModel, tr["match"] as JsonObject, row, [EntityJson.Str(tr["from"]) ?? "", EntityJson.Str(tr["to"]) ?? ""], null) is not { } transitionSql) return null;
        var statusRows = new List<FlowStatusRow>();
        foreach (var r in await RecordDb.RowsAsync(db, statusSql.Sql, statusSql.Parameters, ["id", .. names], ct))
            if (RecordLookups.Id(r["id"]) is { } id)
                statusRows.Add(new FlowStatusRow(id, EntityJson.Show(RecordValues.Shown(r.GetValueOrDefault(title))), active is null || r.GetValueOrDefault(active) is true or 1 or (byte)1, r));
        var pairs = new List<(int, int)>();
        foreach (var r in await RecordDb.RowsAsync(db, transitionSql.Sql, transitionSql.Parameters, ["id", "from", "to"], ct))
            if (RecordLookups.Id(r["from"]) is { } from && RecordLookups.Id(r["to"]) is { } to) pairs.Add((from, to));
        return (Build(flow, rows, statusRows, pairs), statusRows.ToDictionary(s => s.Id));
    }

    /// <summary>A new record with a scope starts in the first active initial status row of its scope (with its mirror); refused when the scope has none.</summary>
    public static async Task<ActionOutcome?> SetInitialAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, Dictionary<string, object?> row, string? userName, CancellationToken ct)
    {
        if (Of(flow, row) is not { } rows) return null;
        if (await ResolveAsync(services, db, flow, rows, row, ct) is not { } resolved) return ActionOutcome.Refused(Msg("The workflow is not set up.", "گردش‌کار درست تنظیم نشده است."));
        if (StatusId(resolved.Flow.Initial is { Initial: true } initial ? initial.Slug : null) is not { } id) return ActionOutcome.Refused(NoInitial);
        if (Changes(type, rows, resolved.Flow, null, resolved.Statuses[id], userName) is not { } changes) return ActionOutcome.Refused(Msg("The workflow is not set up.", "گردش‌کار درست تنظیم نشده است."));
        foreach (var (name, value) in changes) row[name] = value;
        return null;
    }

    /// <summary>
    /// The step of a rows-driven record to the status row <paramref name="target"/> (a status row id, <c>s&lt;id&gt;</c>, or the transition <c>s&lt;from&gt;-s&lt;to&gt;</c>): the gate, the
    /// target is an active status of the scope, the transition row exists; then the write (only from the status read), the computed fields and rollups, and the history row, in one transaction.
    /// </summary>
    public static async Task<ActionOutcome> MoveAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, JsonObject rows, RecordType type, int id, Dictionary<string, object?> row,
        string? target, string? comment, ActionInvocation invocation, CancellationToken ct)
    {
        var notSetUp = ActionOutcome.Refused(Msg("The workflow is not set up.", "گردش‌کار درست تنظیم نشده است."));
        if (EntityJson.Str(rows["gate"]) is { } gate && !await RecordGates.AllowsAsync(services, db, type, gate, id, invocation.Roles, invocation.UserName, ct))
            return ActionOutcome.Refused(RecordGates.MessageOf(type, gate));
        if (await ResolveAsync(services, db, flow, rows, row, ct) is not { } resolved || type.Field(EntityJson.Str(rows["field"])) is not { } field) return notSetUp;
        var current = Current(resolved.Flow, rows, row);
        var toId = StatusId(target is not null && target.Contains('-') ? target[(target.LastIndexOf('-') + 1)..] : target);
        if (toId is null || current is null || resolved.Flow.Leaving(current, TransitionSlug(StatusId(current) ?? 0, toId.Value)) is not { } transition) return ActionOutcome.Refused(NotAvailable);
        if (target!.Contains('-') && target != transition.Slug) return ActionOutcome.Refused(NotAvailable);
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment is { Length: > ModelFlows.MaxComment })
            return ActionOutcome.Refused("comment", Msg($"The comment has at most {ModelFlows.MaxComment} characters.", $"توضیح حداکثر {ModelFlows.MaxComment} نویسه است."));
        var stored = RecordLookups.Id(row.GetValueOrDefault(field.Name));
        if (Changes(type, rows, resolved.Flow, StatusId(current) is { } fromId ? resolved.Statuses.GetValueOrDefault(fromId) : null, resolved.Statuses[toId.Value], invocation.UserName) is not { } changes) return notSetUp;

        return await RecordTransaction.RunAsync(db, async () =>
        {
            var parameters = new List<object?>();
            string Param(object? v) { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
            var set = string.Join(", ", changes.Select(c => { var (column, value) = ModelAdoptions.WriteColumn(type, c.Key, c.Value); return $"{column} = {Param(value)}"; }));
            var still = stored is null ? $"{RecordSql.Column(type, field.Name)} IS NULL" : $"{RecordSql.Column(type, field.Name)} = {Param(stored)}";
            var moved = await RecordAudit.UpdateAsync(db, type, set + ModelAdoptions.Stamp(type, Param(PEMS.Application.Common.ActorName.Resolve(invocation.UserName))), $"{RecordSql.Sys(type, "id")} = {Param(id)} AND {still}", parameters, changes, invocation.UserName, ct);
            if (moved == 0) return ActionOutcome.Refused(Msg("The record was changed meanwhile; reload and try again.", "رکورد هم‌زمان تغییر کرد؛ دوباره بارگذاری کنید و دوباره تلاش کنید."));
            var before = new Dictionary<string, object?>(row, StringComparer.Ordinal);
            foreach (var (name, value) in changes) row[name] = value;
            if (await RecordWrites.AfterStatusMoveAsync(services, db, type, before, row, invocation.UserName, ct) is { } uncomputable) return uncomputable;
            await ModelFlows.WriteHistoryAsync(db, type, id, transition.Slug, current, transition.To, comment, null, invocation.UserName, await ModelFlowActors.EmployeeOfAsync(db, invocation.UserName, ct), ct);
            // SCRUM-1250 (Tasks): the notifications linked to a record that is closed are resolved; the effects of "notify" tell the people the step concerns
            if (rows["resolve"] is JsonArray && changes.Count > 0 && resolved.Flow.Status(transition.To) is { Final: true } && !(resolved.Flow.Status(current) is { Final: true }))
                await RecordNotify.ResolveAsync(services, id, EntityJson.Names(rows["resolve"]));
            foreach (var told in (rows["notify"] as JsonArray ?? []).OfType<JsonObject>())
                await RecordNotify.SendAsync(services, db, type, id, before, row, told, type.Key, invocation, ct);
            return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture), ["status"] = toId.Value.ToString(CultureInfo.InvariantCulture) });
        }, ct);
    }
}
