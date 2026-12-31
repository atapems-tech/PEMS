using PEMS.UI.Abstractions;
using System.Text.Json.Nodes;
using PEMS.Application.Migration;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

// The apply step of a data feed.

/// <summary>What a feed run did, per data set: the plan (counts per action, rows with errors) and whether anything was written.</summary>
public sealed record FeedDataSetResult(string Entity, string Mode, int Added, int Changed, int Skipped, IReadOnlyList<FeedRowPlan> Refused);

public sealed record FeedApplyResult(bool Ok, bool Written, IReadOnlyList<FeedDataSetResult> DataSets, TranslatableText? Error)
{
    public TranslatableText Summary => Error ?? Joined(" ", DataSets.Select(d =>
        DefaultTexts.Format("package.fed", d.Entity, d.Mode, d.Added, d.Changed, d.Skipped, d.Refused.Count)));
}

public sealed class PackageFeedApplier(IServiceScopeFactory scopes, EntityCatalog catalog, IActionTransaction transaction)
{
    public const int MaxRowsPerDataSet = 50_000, MaxReasons = 5;

    /// <summary>The key fields and rows of a data file; throws <see cref="PackageRefusedException"/> when the file is not in the format.</summary>
    public static (IReadOnlyList<string> KeyFields, IReadOnlyList<IReadOnlyDictionary<string, string?>> Rows) ReadDataFile(byte[] bytes)
    {
        JsonObject root;
        try { root = JsonNode.Parse(bytes) as JsonObject ?? throw new PackageRefusedException(DefaultTexts.Text("packageProblem.dataFileShape")); }
        catch (System.Text.Json.JsonException) { throw new PackageRefusedException(DefaultTexts.Text("packageProblem.dataFileNotJson")); }
        var keys = (root["keyFields"] as JsonArray)?.Select(n => Str(n) ?? "").Where(k => k.Length > 0).ToList() ?? [];
        if (keys.Count == 0) throw new PackageRefusedException(DefaultTexts.Text("packageProblem.dataFileKeys"));
        if (root["rows"] is not JsonArray rows) throw new PackageRefusedException(DefaultTexts.Text("packageProblem.dataFileRows"));
        if (rows.Count > MaxRowsPerDataSet) throw new PackageRefusedException(DefaultTexts.Format("packageProblem.dataFileTooMany", MaxRowsPerDataSet));
        var list = new List<IReadOnlyDictionary<string, string?>>();
        foreach (var node in rows)
        {
            if (node is not JsonObject o) throw new PackageRefusedException(DefaultTexts.Text("packageProblem.dataFileRow"));
            list.Add(o.ToDictionary(p => p.Key, p => AsText(p.Value), StringComparer.Ordinal));
        }
        return (keys, list);
    }

    public async Task<FeedApplyResult> ApplyAsync(PackageManifest manifest, IReadOnlyDictionary<string, byte[]> files, IReadOnlyCollection<string> roles,
        bool dryRun = false, bool allOrNothing = true, CancellationToken ct = default)
    {
        var results = new List<FeedDataSetResult>();
        var steps = new List<Func<Task>>();
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        foreach (var set in manifest.DataSets)
        {
            var entity = catalog.Get(set.Entity);
            if (entity is not { IsWritten: true }) return new FeedApplyResult(false, false, results, DefaultTexts.Format("package.entityNotFed", set.Entity));
            (IReadOnlyList<string> keys, IReadOnlyList<IReadOnlyDictionary<string, string?>> rows) data;
            try { data = ReadDataFile(files[set.File]); }
            catch (PackageRefusedException ex) { return new FeedApplyResult(false, false, results, Joined(": ", [set.File, ex.Reason])); }

            if (await db.TableAsync(entity.Name, ct) is not { } table)
                return new FeedApplyResult(false, false, results, DefaultTexts.Format("package.noTable", entity.Name));
            var planned = await PlanAsync(table, entity, set.Mode, data.keys, data.rows, ct);
            results.Add(new FeedDataSetResult(entity.Name, set.Mode, planned.Plan.Count(FeedRowAction.Add), planned.Plan.Count(FeedRowAction.Change),
                planned.Plan.Count(FeedRowAction.Skip), planned.Plan.Rows.Where(r => r.Action == FeedRowAction.Refuse).ToList()));
            if (planned.Plan.Count(FeedRowAction.Add) > 0
                && !await entity.MayWriteAsync(scope.ServiceProvider, entity.CreatePermission, roles, ct))
                return new FeedApplyResult(false, false, results, DefaultTexts.Format("package.mayNotAdd", entity.Name));
            if (planned.Plan.Count(FeedRowAction.Change) > 0
                && !await entity.MayWriteAsync(scope.ServiceProvider, entity.EditPermission, roles, ct))
                return new FeedApplyResult(false, false, results, DefaultTexts.Format("package.mayNotChange", entity.Name));
            steps.Add(planned.Write);
        }

        var refused = results.Sum(r => r.Refused.Count);
        if (dryRun || (allOrNothing && refused > 0))
            return new FeedApplyResult(refused == 0, false, results, refused > 0 && !dryRun ? NothingFed(results, refused) : null);

        var outcome = await transaction.RunAsync(async () =>
        {
            foreach (var write in steps) await write();
            return ActionOutcome.Done();
        }, ct);
        return outcome.Ok ? new FeedApplyResult(true, true, results, null)
            : new FeedApplyResult(false, false, results, DefaultTexts.Text("package.feedNotWritten"));
    }

    /// <summary>That nothing was written, the first refused rows with their reasons, and how many more there are.</summary>
    private static TranslatableText NothingFed(IEnumerable<FeedDataSetResult> results, int refused) => Joined(" ",
    [
        DefaultTexts.Format("package.nothingFed", refused),
        .. results.SelectMany(s => s.Refused.Select(r => Joined(", ", [s.Entity, DefaultTexts.Format("package.rowProblem", r.Row, r.Error)]))).Take(MaxReasons),
        .. refused > MaxReasons ? new[] { DefaultTexts.Format("screen.more2", refused - MaxReasons) } : [],
    ]);

    private static async Task<(FeedPlan Plan, Func<Task> Write)> PlanAsync(TableRows table, EntityRegistration entity, string mode,
        IReadOnlyList<string> keyFields, IReadOnlyList<IReadOnlyDictionary<string, string?>> rows, CancellationToken ct)
    {
        var byKey = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var stored in await table.ReadAsync(ct))
        {
            var key = FeedPlanner.KeyOf(keyFields.Where(stored.ContainsKey).ToDictionary(f => f, f => (string?)EntityJson.Show(stored[f])), keyFields);
            if (key.Length > 0) byKey.TryAdd(key, stored);
        }
        var existing = byKey.ToDictionary(p => p.Key, p => (IReadOnlyDictionary<string, string?>)p.Value.ToDictionary(c => c.Key,
            c => (string?)EntityJson.Show(c.Value), StringComparer.Ordinal), StringComparer.Ordinal);

        var plan = FeedPlanner.Plan(entity.Name, mode, rows, keyFields, existing, row => row.Select(f =>
            !entity.Writable.Contains(f.Key) && !keyFields.Contains(f.Key) ? DefaultTexts.Format("package.fieldNotFed", f.Key)
                : !table.Columns.TryGetValue(f.Key, out var column) ? DefaultTexts.Format("package.fieldUnknown", f.Key, entity.Name)
                : Refusal(column, f.Value)).FirstOrDefault(e => e is not null));
        async Task Write()
        {
            foreach (var planned in plan.Rows)
            {
                var row = rows[planned.Row - 1];
                if (planned.Action == FeedRowAction.Add) await table.InsertAsync(Typed(row, table), ct);
                else if (planned.Action == FeedRowAction.Change && byKey.TryGetValue(planned.Key, out var stored))
                    await table.UpdateAsync(table.KeyOf(stored), Typed(row.Where(f => planned.ChangedFields.Contains(f.Key)), table), ct);
            }
        }
        return (plan, Write);
    }

    /// <summary>Why a column does not take a text; null when it does.</summary>
    private static TranslatableText? Refusal(TableColumn column, string? text)
        => EntityJson.Convert(column.Type, text) switch
        {
            EntityJson.NotConvertible => DefaultTexts.Format("package.valueDoesNotFit", column.Name),
            null when column is { IsRequired: true, IsText: true } => DefaultTexts.Format("package.fieldNeedsValue", column.Name),
            string value when value.Length > column.MaxLength => DefaultTexts.Format("package.valueTooLong", column.Name, column.MaxLength),
            _ => null,
        };

    private static Dictionary<string, object?> Typed(IEnumerable<KeyValuePair<string, string?>> row, TableRows table)
        => row.ToDictionary(f => f.Key, f => EntityJson.Convert(table.Column(f.Key).Type, f.Value), StringComparer.Ordinal);
}
