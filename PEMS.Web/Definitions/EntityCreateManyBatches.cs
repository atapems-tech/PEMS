using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1350: "batch" of entity.createMany: a snapshot of any size.
//   { "entity": "HandoverItem", "batch": 1000, "sources": [ ... ] }
// The rows are written batch by batch, each batch in one save, all of them inside the one transaction of the action (or one of the step's own when none is open), so a failure leaves nothing.
// A written batch is let go before the next one, so the save of the last batch costs what the first one did. With batch there is no cap on the number of rows unless the step or a source
// says "limit"; without batch the step is one save of at most EntityCreateManyAction.MaxRows rows, as before.

/// <summary>The <c>batch</c> input of <c>entity.createMany</c>.</summary>
public static class EntityCreateManyBatches
{
    public const string Property = "batch";
    public const int MaxBatch = 5000;

    /// <summary>The rows of one save; null when the step has no (valid) <c>batch</c>.</summary>
    public static int? Size(JsonObject parameters) => parameters[Property] is JsonValue v && v.TryGetValue<int>(out var size) && size is >= 1 and <= MaxBatch ? size : null;

    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[Property] is not null && Size(parameters) is null) errors.Add(new("/" + Property, "out-of-range", "Def_Err_Range", $"batch is a whole number from 1 to {MaxBatch}: the rows of one save."));
    }

    /// <summary>The most rows the step may create: its <c>limit</c>, else none with <c>batch</c>, else <paramref name="usual"/>.</summary>
    public static int Cap(JsonObject parameters, int usual)
        => parameters["limit"] is JsonValue v && v.TryGetValue<int>(out var limit) ? limit : Size(parameters) is null ? usual : int.MaxValue;

    /// <summary>Writes the rows: one save, or with a <paramref name="size"/> one save for each batch, all in one transaction.</summary>
    public static async Task SaveAsync(PEMSDbContext db, IReadOnlyList<object> rows, int? size, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        if (size is not { } each || rows.Count <= each)
        {
            foreach (var row in rows) db.Add(row);
            await db.SaveChangesAsync(ct);
            return;
        }
        await RecordTransaction.RunAsync(db, async () =>
        {
            var held = db.ChangeTracker.Entries().Select(e => e.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
            foreach (var batch in rows.Chunk(each))
            {
                foreach (var row in batch) db.Add(row);
                await db.SaveChangesAsync(ct);
                // the written rows and their audit rows; what the steps before this one read stays
                foreach (var entry in db.ChangeTracker.Entries().Where(e => !held.Contains(e.Entity)).ToList()) entry.State = EntityState.Detached;
            }
            return true;
        }, _ => true, ct);
    }
}
