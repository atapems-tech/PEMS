using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2f): the model section "index": a record is kept in the knowledge base (the semantic search) when it is written.
//   "index": { "target": "knowledge-base", "type": "Letter", "text": ["letter-number", "subject", "body"], "plain": ["body"] }
// "when": "not isEmpty(row['received-at'])" (SCRUM-1374) keeps an entry only for a record it holds for (an expression over row): a table that holds more than one kind of rows, some of them confidential.
// "parents" (SCRUM-1342) names the records the row belongs to; the entry is found when they are (RecordFindable).
// After the record is written (a create, an update, in any pipeline: a form action, a flow effect, an import) the texts of the listed fields, in that order and joined by one space, are given to
// the knowledge base as the entry (type, id) of the record; a text that is empty or only white space is left out and a record with no text keeps its old entry. "plain" names the fields whose HTML
// is reduced to its text first (a rich-text body): every tag becomes one space. Best effort, as the search is not the record: a knowledge base that is not set up, an embedding service that is
// down or any failure of the entry never refuses or undoes the write of the record. The write only queues the entry (RecordIndexQueue): a background service makes it in its own scope, after the commit.

/// <summary>The index input of a model: the entry type, the fields whose texts make the entry and which of them hold HTML.</summary>
public sealed record RecordIndexSpec(string Type, IReadOnlyList<string> Text, IReadOnlySet<string> Plain, string? When = null)
{
    public IReadOnlyList<RecordIndexParent> Parents { get; init; } = [];
}

public static class RecordIndex
{
    public const string KnowledgeBase = "knowledge-base";
    public const int MaxText = 10, MaxType = 50;
    private static readonly string[] Roots = ["row"];
    private static readonly CatalogInputs ParentInputs = CatalogInputs.Of("index.parent");
    private static readonly Regex Tag = new("<.*?>", RegexOptions.Compiled);

    /// <summary>The index input of a payload, null when there is none or it is not valid (<see cref="Validate"/> reports why).</summary>
    public static RecordIndexSpec? Parse(JsonNode? node, IReadOnlyList<RecordField> fields)
    {
        if (node is not JsonObject o || EntityJson.Str(o["target"]) != KnowledgeBase || EntityJson.Str(o["type"]) is not { Length: > 0 } type) return null;
        var text = EntityJson.Names(o["text"]);
        return text.Count == 0 ? null : new RecordIndexSpec(type, text, EntityJson.Names(o["plain"]).ToHashSet(StringComparer.Ordinal), EntityJson.Str(o["when"])) { Parents = ParentsOf(o["parents"], fields) };
    }

    /// <summary>The parents of the input; one that names no model hides its rows.</summary>
    private static List<RecordIndexParent> ParentsOf(JsonNode? node, IReadOnlyList<RecordField> fields)
        => (node as JsonArray ?? []).OfType<JsonObject>().Select(p => (Entry: p, Field: EntityJson.Str(p["field"]) ?? ""))
            .Select(p => new RecordIndexParent(p.Field, EntityJson.Str(p.Entry["model"]) ?? fields.FirstOrDefault(f => f.Name == p.Field)?.Target ?? "", p.Entry["where"] as JsonObject)).ToList();

    private static void ValidateParents(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray { Count: > 0 } parents) { errors.Add(new("/index/parents", "wrong-type", "Def_Err_Type", "parents is a list of { field, model, where }.")); return; }
        for (var i = 0; i < parents.Count; i++)
        {
            var parent = parents[i] as JsonObject ?? [];
            var field = type.Field(EntityJson.Str(parent["field"]) ?? "");
            foreach (var name in ParentInputs.Unknown(parent)) errors.Add(new($"/index/parents/{i}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of a parent."));
            if (field is not { Type: "lookup" or "number" }) errors.Add(new($"/index/parents/{i}/field", "unknown-field", "Def_Err_UnknownField", "field is a lookup or a number of the model with the id of the parent."));
            if (!RecordSql.IsModelKey(EntityJson.Str(parent["model"]) ?? field?.Target, out _, out _)) errors.Add(new($"/index/parents/{i}/model", "required", "Def_Err_Required", "model is the model of the parent (module.model); a lookup to a model needs none."));
            if (parent["where"] is { } where && !RecordWhere.IsWhere(where, requireEntry: true)) errors.Add(new($"/index/parents/{i}/where", "wrong-type", "Def_Err_Type", "where is a condition on the fields of the row."));
        }
    }

    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new("/index", "wrong-type", "Def_Err_Type", "index is { target, type, text, plain, when, parents }.")); return; }
        foreach (var p in o.Select(x => x.Key).Where(k => k is not ("target" or "type" or "text" or "plain" or "when" or "parents")))
            errors.Add(new($"/index/{p}", "unknown-property", "Def_Err_UnknownProperty", $"'{p}' is not a property of index."));
        if (EntityJson.Str(o["target"]) != KnowledgeBase) errors.Add(new("/index/target", "invalid", "Def_Err_Type", $"target is '{KnowledgeBase}' (the only place a record is indexed in today)."));
        if (EntityJson.Str(o["type"]) is not { Length: > 0 and <= MaxType }) errors.Add(new("/index/type", "required", "Def_Err_Required", $"type is the name of the entry type (1 to {MaxType} characters)."));
        var text = EntityJson.Names(o["text"]);
        if (o["text"] is not JsonArray || text.Count is 0 or > MaxText || text.Distinct(StringComparer.Ordinal).Count() != text.Count)
            errors.Add(new("/index/text", "required", "Def_Err_Required", $"text is the list of 1 to {MaxText} different text fields."));
        foreach (var name in text.Where(n => type.Field(n) is not { Type: "text" }))
            errors.Add(new("/index/text", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a text field of the model."));
        var plain = EntityJson.Names(o["plain"]);
        if (o["plain"] is { } && o["plain"] is not JsonArray) errors.Add(new("/index/plain", "wrong-type", "Def_Err_Type", "plain is a list of fields of text."));
        if (o["when"] is { } when && EntityJson.Str(when) is var condition && (condition is not { Length: > 0 } || !ExpressionCompiler.TryCompile(condition, out _, out _, Roots)))
            errors.Add(new("/index/when", "wrong-type", "Def_Err_Expression", "when is an expression over row."));
        ValidateParents(o["parents"], type, errors);
        foreach (var name in plain.Where(n => !text.Contains(n))) errors.Add(new("/index/plain", "unknown-field", "Def_Err_UnknownField", $"'{name}' of plain is not one of text."));
    }

    /// <summary>The entry text of <paramref name="row"/>: the values of the listed fields, tags of the plain ones reduced to spaces, joined by one space; empty ones left out.</summary>
    public static string Content(RecordIndexSpec spec, IReadOnlyDictionary<string, object?> row)
        => string.Join(" ", spec.Text.Select(n =>
        {
            var value = EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(n)));
            return spec.Plain.Contains(n) && !string.IsNullOrWhiteSpace(value) ? Tag.Replace(value, " ") : value;
        }).Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>Whether the record has an entry; a condition that cannot be worked out keeps it out.</summary>
    private static bool Kept(RecordIndexSpec spec, IReadOnlyDictionary<string, object?> row)
    {
        if (spec.When is not { } when) return true;
        try { return ExpressionCompiler.Compile(when, Roots).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["row"] = row.ToDictionary(c => c.Key, c => (object?)RecordValues.Shown(c.Value), StringComparer.Ordinal) }, DateTime.Now)); }
        catch (ExpressionException) { return false; }
    }

    /// <summary>
    /// The entry of the written row, null for a type without the input, a record without an id or a text. Pure: nothing is awaited and nothing is written, so the write pipeline never waits on the
    /// embedding service (SCRUM-1250, review finding 7).
    /// </summary>
    public static RecordIndexEntry? Plan(RecordType type, IReadOnlyDictionary<string, object?> row)
    {
        if (type.Index is not { } spec || RecordLookups.Id(row.GetValueOrDefault("id")) is not { } id || !Kept(spec, row)) return null;
        var content = Content(spec, row);
        return content.Length > 0 ? new RecordIndexEntry(spec.Type, id, content) : null;
    }

    /// <summary>
    /// The <c>index</c> step: hands the entry of the written row to the <see cref="RecordIndexQueue"/>, which a background service drains in its own scope and context. In an open transaction the entry
    /// is held (<see cref="RecordIndexPending"/>) and goes to the queue only when <see cref="RecordTransaction"/> commits it, so a rolled-back write leaves no entry. Never waits, never refuses.
    /// </summary>
    public static void Apply(IServiceProvider services, PEMS.Persistence.Context.PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> row)
    {
        if (Plan(type, row) is not { } entry || services.GetService<RecordIndexQueue>() is not { } queue) return;
        if (db.Database.CurrentTransaction is null) queue.Publish(entry);
        else RecordIndexPending.Hold(db, queue, entry);
    }
}

/// <summary>One knowledge-base entry to make: the type and id of the record and the text of its entry.</summary>
public sealed record RecordIndexEntry(string Type, int Id, string Content);

/// <summary>
/// The hand-over from the write pipeline to the background indexer (SCRUM-1250): a bounded queue shared by the whole host. When it is full the oldest waiting entry is dropped (a bulk import never
/// slows or blocks the write; the entry of a record is made again by its next write).
/// </summary>
public sealed class RecordIndexQueue
{
    private readonly System.Threading.Channels.Channel<RecordIndexEntry> _channel =
        System.Threading.Channels.Channel.CreateBounded<RecordIndexEntry>(new System.Threading.Channels.BoundedChannelOptions(2000) { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest, SingleReader = true });

    public bool Publish(RecordIndexEntry entry) => _channel.Writer.TryWrite(entry);

    public IAsyncEnumerable<RecordIndexEntry> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>The entries of the writes of one context that wait for their transaction to commit; <see cref="RecordTransaction"/> releases them after the commit and drops them on a rollback.</summary>
internal static class RecordIndexPending
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PEMS.Persistence.Context.PEMSDbContext, List<(RecordIndexQueue Queue, RecordIndexEntry Entry)>> Held = new();

    public static void Hold(PEMS.Persistence.Context.PEMSDbContext db, RecordIndexQueue queue, RecordIndexEntry entry)
    {
        var list = Held.GetOrCreateValue(db);
        lock (list) list.Add((queue, entry));
    }

    public static void Release(PEMS.Persistence.Context.PEMSDbContext db)
    {
        if (!Held.TryGetValue(db, out var list)) return;
        lock (list) { foreach (var (queue, entry) in list) queue.Publish(entry); list.Clear(); }
    }

    public static void Discard(PEMS.Persistence.Context.PEMSDbContext db)
    {
        if (!Held.TryGetValue(db, out var list)) return;
        lock (list) list.Clear();
    }
}

/// <summary>Makes the knowledge-base entries of <see cref="RecordIndexQueue"/> in a scope of its own, best effort: a knowledge base that is not set up or an embedding service that is down only skips the entry.</summary>
public sealed class RecordIndexBackgroundService(IServiceScopeFactory scopes, RecordIndexQueue queue, ILogger<RecordIndexBackgroundService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var entry in queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (scope.ServiceProvider.GetService<IKnowledgeBaseService>() is { } knowledge) await knowledge.IndexAsync(entry.Type, entry.Id, entry.Content);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogDebug(ex, "The knowledge-base entry of {Type} {Id} was not made.", entry.Type, entry.Id);   // the entry is a convenience for the search, never the record
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the host is stopping
        }
    }
}
