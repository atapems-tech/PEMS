using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

// the run over every published list that writes into a model: the lists in their order, then the links between their rows
public static partial class RecordReferenceDataApplier
{
    /// <summary>What the lists of one run share, and what was written so far.</summary>
    private sealed record SeedRun(PEMSDbContext Db, RecordModelRegistry Registry, IRichTextSanitizerService? Sanitizer, List<string> Problems,
        ShipDecisions? Decisions)
    {
        /// <summary>The links go in after every list is applied: a row may link to a row of another list.</summary>
        public List<PendingLinks> Pending { get; } = [];
        public int Inserted { get; set; }
        public int Updated { get; set; }
        public int Retired { get; set; }
        public int Added { get; set; }
        public int Filled { get; set; }
    }

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("RecordReferenceDataApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        if (!db.Database.IsSqlServer()) return problems;
        var samplesOn = string.Equals(services.GetService<IConfiguration>()?[SamplesSetting], "true", StringComparison.OrdinalIgnoreCase);
        var registry = new RecordModelRegistry(services.GetRequiredService<IDefinitionStore>());
        var published = await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync("reference-data", "core", ct);
        var lists = ReferenceDataCatalog.Effective(published, problems).Concat(samplesOn ? Samples() : []).DistinctBy(d => d.Key)
            .Select(d => (Definition: d, Target: ReferenceDataPart.Target(d.PayloadJson)))
            .Where(l => l.Target.RecordModel is not null && (samplesOn || !l.Target.Sample))
            .OrderBy(l => l.Target.Sample).ThenBy(l => IsForeign(l.Definition.Key, l.Target.RecordModel!))
            .ThenBy(l => l.Definition.Key, StringComparer.Ordinal).ToList();
        var run = new SeedRun(db, registry, services.GetService<IRichTextSanitizerService>(), problems, services.GetService<ShipDecisions>());
        // the samples lie in files for all modules; those of a module this installation does not have are not for it
        foreach (var sample in lists.Where(l => l.Target.Sample).ToList())
            if (await registry.GetAsync(sample.Target.RecordModel!, ct) is null) lists.Remove(sample);
        foreach (var (definition, recordModelKey) in await TargetsFirstAsync(registry, lists.Select(l => (l.Definition, l.Target.RecordModel!)).ToList(), ct))
            await ApplyListAsync(run, definition, recordModelKey, ct);

        var linked = 0;
        foreach (var batch in run.Pending.GroupBy(p => p.Type.Key))
            try { linked += await LinkAsync(db, batch.ToList(), problems, ct); }
            catch (Exception ex) when (IsRefusedWrite(ex)) { problems.Add($"reference-data {batch.Key}: links: {ex.Message}"); }
        log?.LogInformation("Record reference data: {Lists} lists, {Inserted} rows added, {Updated} updated, {Retired} retired, {Added} added by identity, "
            + "{Filled} filled, {Linked} links added (samples {Samples}).",
            lists.Count, run.Inserted, run.Updated, run.Retired, run.Added, run.Filled, linked, samplesOn ? "on" : "off");
        foreach (var p in problems) log?.LogWarning("Record reference data: {Problem}", p);
        return problems;
    }

    /// <summary>The records of a demo installation: files beside the program, which no release holds (tools/release/release_list.py).</summary>
    private static IEnumerable<PublishedDefinition> Samples()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "definitions-samples");
        return !Directory.Exists(folder) ? [] : Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)
            .SelectMany(file => ReferenceDataPart.Lists(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file)))
            .Select(l => new PublishedDefinition("reference-data", l.Key, "core", 1, l.PayloadJson, "", "{}"));
    }

    private static async Task<IReadOnlyList<(PublishedDefinition Definition, string RecordModel)>> TargetsFirstAsync(RecordModelRegistry registry,
        List<(PublishedDefinition Definition, string RecordModel)> lists, CancellationToken ct)
    {
        var targets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var key in lists.Select(l => l.RecordModel).Distinct())
            targets[key] = (await registry.GetAsync(key, ct))?.Fields.Where(f => f.Type == "lookup" && f.Target != key).Select(f => f.Target)
                .OfType<string>().ToHashSet(StringComparer.Ordinal) ?? [];
        var ordered = new List<(PublishedDefinition, string)>();
        while (lists.Count > 0)
        {
            var next = Math.Max(0, lists.FindIndex(l => !lists.Any(other => targets[l.RecordModel].Contains(other.RecordModel))));
            ordered.Add(lists[next]);
            lists.RemoveAt(next);
        }
        return ordered;
    }

    private static bool IsRefusedWrite(Exception ex) => ex is System.Data.Common.DbException or GridQueryException or ArgumentException;

    /// <summary>One list: what keeps it from being written is a problem, else its rows are written.</summary>
    private static async Task ApplyListAsync(SeedRun run, PublishedDefinition definition, string recordModelKey, CancellationToken ct)
    {
        void Problem(string text) => run.Problems.Add($"reference-data {definition.Key}: {text}");
        var type = await run.Registry.GetAsync(recordModelKey, ct);
        if (type is null) { Problem($"the model '{recordModelKey}' does not exist."); return; }
        if (type.Fixed) { Problem($"the access of {type.Key} is fixed; no list writes it."); return; }
        var options = ReferenceDataPart.Options(definition.PayloadJson);
        var key = KeyName(type, ReferenceDataPart.KeyField(definition.PayloadJson));
        if (key is null && options.AddMissing is null) { Problem($"{type.Key} has no unique field to key the rows by (name one with keyField)."); return; }
        if (options.OnlyEmpty && await RecordDb.ScalarAsync(run.Db, $"SELECT TOP (1) 1 FROM {RecordSql.Quoted(type.Key)};", [], ct) is not null) return;
        var rows = options.File is { } file ? SeedFiles.Rows(file) : ReferenceDataPart.Rows(definition.PayloadJson);
        if (rows is null) { Problem($"the data file '{options.File!.Name}' is not shipped."); return; }
        if (Unfit(type, key, rows, options) is { } unfit) { Problem(unfit); return; }
        try { await WriteListAsync(run, type, key, definition.Key, options, rows, ct); }
        catch (Exception ex) when (IsRefusedWrite(ex)) { Problem(ex.Message); }
    }

    /// <summary>Writes the rows of a list: only the missing ones when it names an identity (<c>addMissing</c>), else by the plan over the stored
    /// rows.</summary>
    private static async Task WriteListAsync(SeedRun run, RecordModel type, string? key, string list, SeedOptions options,
        IReadOnlyList<ShippedRow> rows, CancellationToken ct)
    {
        var (db, registry, sanitizer, problems, _) = run;
        foreach (var ensure in options.Ensure) await EnsureAsync(db, registry, ensure, problems, list, ct);
        var shipped = new List<ShippedRow>();
        foreach (var r in rows)
        {
            var values = Clean(type, sanitizer, await CanonicalAsync(db, registry, type, r, problems, list, ct));
            shipped.Add(r with { Values = values, Fill = await CanonicalFillAsync(db, registry, type, r.Fill, r.Key, problems, list, ct) });
        }
        var defaults = (await CanonicalFillAsync(db, registry, type, options.Defaults, "defaults", problems, list, ct)).ToDictionary(v => v.Key, v => v.Value);
        if (options.AddMissing is { } identity)
        {
            run.Added += await AddMissingAsync(db, type, list, identity, shipped, defaults, ct);
            return;
        }
        var names = shipped.SelectMany(r => r.Values.Keys).Distinct(StringComparer.Ordinal).ToList();
        var stored = await StoredAsync(db, registry, type, key!, list, names, options, ct);
        var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == list).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal);
        foreach (var step in ReferenceDataSync.Plan(shipped, stored, states.Keys))
        {
            var row = shipped.FirstOrDefault(r => r.Key == step.Key);
            await StepAsync(db, type, key!, list, step, row, defaults, options, states, problems, run.Decisions, ct);
            if (step.Action == RowAction.Insert) run.Inserted++;
            if (step.Action == RowAction.Update) run.Updated++;
            if (step.Action == RowAction.Retire) run.Retired++;
            // fill: the fields of an existing row that are still empty (a row just inserted got them with its insert)
            if (row is { Fill.Count: > 0 } && step.Action != RowAction.Insert && await FillAsync(db, type, key!, row, ct) > 0) run.Filled++;
            if (row is { Links.Count: > 0 }) run.Pending.Add(new PendingLinks(type, key!, row.Key, list, row.Links));
        }
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
    }
}
