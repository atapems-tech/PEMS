using System.Data.Common;
using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>Conversion of an existing customer database: a converted model takes over the table of its old record type, once, with every row.</summary>
public static partial class ModelSchemaApplier
{
    /// <summary>
    /// the record table a model takes over: its columns and whether it is already in the module's schema under its old name (a half move); null when there is
    /// none to take (never there, already moved, or, when the model's table exists, empty). <see cref="LegacySource.Blocked"/>: the model's table exists and
    /// both have rows, so nothing is moved.
    /// </summary>
    private sealed record LegacySource(IReadOnlyCollection<string> Columns, bool Transferred, bool Blocked = false);

    private static async Task<LegacySource?> LegacySourceAsync(PEMSDbContext db, ModelTable model, ModelLegacy legacy, bool targetExists, CancellationToken ct)
    {
        var transferred = ModelSchemaPlanner.TransferredName(model.Module, legacy);
        var columns = await ColumnsOfAsync(db, transferred, ct);
        var table = transferred;
        if (columns.Count == 0) { table = ModelLegacy.Table(legacy.RecordType); columns = await ColumnsOfAsync(db, table, ct); }
        if (columns.Count == 0) return null;
        var source = new LegacySource(columns, table == transferred);
        if (!targetExists) return source;
        // the model's table exists too: an empty one made over a half move gives way to the old rows; an empty old table (made again by the record schema) is
        // left alone
        if (!await HasRowsAsync(db, table, ct)) return null;
        return await HasRowsAsync(db, ModelSql.Table(model.Module, model.Slug), ct) ? source with { Blocked = true } : source;
    }

    /// <summary>The columns of a table (a bracketed two-part name built from checked keys); empty when the table does not exist.</summary>
    private static async Task<List<string>> ColumnsOfAsync(PEMSDbContext db, string table, CancellationToken ct)
    {
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [table], ct), CultureInfo.InvariantCulture) == 0)
            return [];
        return (await RecordDb.RowsAsync(db, ModelSql.Columns.Replace("@table", "@p0"), [table], ["name", "type", "max", "precision", "scale"], ct))
            .Select(r => (string)r["name"]!).ToList();
    }

    private static async Task<bool> HasRowsAsync(PEMSDbContext db, string table, CancellationToken ct)
        => Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {table}) THEN 1 ELSE 0 END;", [], ct),
            CultureInfo.InvariantCulture) == 1;

    /// <summary>Whether a row still waits for a choice fill; never when the value list's table is gone; always when the choice column is not there yet (a plan,
    /// or just added).</summary>
    private static async Task<bool> ChoicePendingAsync(PEMSDbContext db, ModelTable model, ModelLegacyChoice choice, ExistingTable existing,
        CancellationToken ct)
    {
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [ModelLegacy.Table(choice.RecordType)], ct),
            CultureInfo.InvariantCulture) == 0) return false;
        if (!existing.Columns.ContainsKey(choice.Field)) return true;
        return Convert.ToInt32(await RecordDb.ScalarAsync(db, ModelSchemaPlanner.ChoicePending(model, choice), [], ct), CultureInfo.InvariantCulture) == 1;
    }

    private sealed partial class Work
    {
        // a converted model takes over its record table once, with every row, instead of a new empty table: at start, after a migrator package and when a
        // change set publishes the model (the release step); a plan (dry run) lists the move and leaves the columns the model adds for after it. Recovery: the
        // move runs as one transaction (all or nothing); a move that stopped halfway before that (the table transferred but not renamed, an empty model table
        // made over it, a column not renamed, a choice not filled) is finished the answer: whether the columns of the model may be planned now, and the table
        // as it stands after the move
        private async Task<(bool GoOn, ExistingTable? Existing)> MoveAsync(ModelTable model, ModelLegacy legacy, ExistingTable? existing, string where)
        {
            var (asked, source) = await ReadingAsync(where, () => LegacySourceAsync(db, model, legacy, existing is not null, ct));
            if (!asked) return (false, existing);
            if (source is { Blocked: true })
                { _problems.Add($"{where}: both its table and the record table of {legacy.RecordType} have rows; the record table is not moved over it, merge "
                    + "them by hand."); source = null; }
            if (source is { Blocked: false })
            {
                var move = ModelSchemaPlanner.Move(model, source.Columns, source.Transferred, replaceEmpty: existing is not null);
                _planned.AddRange(move);
                if (dryRun) { _planned.AddRange(ModelSchemaPlanner.FillChoices(model)); return (false, existing); }
                if (!await AllAsync(move, model))
                { _problems.Add($"{where}: the table of {legacy.RecordType} was not moved (the move was rolled back as a whole); the model's table waits, the "
                    + "move runs again at the next start."); return (false, existing); }
                (asked, existing) = await ReadingAsync(where, () => ReadAsync(db, model, ct));
                if (!asked) return (false, null);
                if (existing is null)
                    { _problems.Add($"{where}: the moved table of {legacy.RecordType} is not found; the model's table waits."); return (false, null); }
            }
            if (existing is null || ModelSchemaPlanner.Resume(model, existing) is not { Count: > 0 } resume) return (true, existing);
            _planned.AddRange(resume);
            if (dryRun) return (true, existing);
            // the slugs are not added empty next to the columns that hold their data
            if (!await AllAsync(resume, model))
                { _problems.Add($"{where}: the columns of the moved table were not renamed; the columns the model adds wait for the next start.");
                    return (false, existing); }
            return await ReadingAsync(where, () => ReadAsync(db, model, ct));
        }

        // a choice fill runs while a row waits for it, not only right after the move, so a fill that failed is done at the next start
        private async Task FillAsync(ModelTable model, ModelLegacyChoice choice, ExistingTable existing)
        {
            var fill = ModelSchemaPlanner.FillChoice(model, choice);
            try { if (!await ChoicePendingAsync(db, model, choice, existing, ct)) return; }
            catch (DbException ex) { _problems.Add($"{fill.Change} {fill.Target}: {ex.Message}"); return; }
            _planned.Add(fill);
            if (!dryRun && await ModelSchemaApplier.RunAsync(db, fill, model.Version, _ledger, _problems, ct)) _applied++;
        }

        // a value a customer added to the value list is kept in the rows (the engine keeps a choice a row holds); it is reported until it is one of the field's
        // choices
        private async Task ReportHeldAsync(ModelTable model, ModelLegacyChoice choice)
        {
            List<string> held;
            try { held = (await RecordDb.RowsAsync(db, ModelSchemaPlanner.HeldChoices(model, choice), [], ["value"], ct))
                .Select(r => Convert.ToString(r["value"], CultureInfo.InvariantCulture) ?? "").ToList(); }
            catch (DbException) { return; }   // the choice column is not there yet: the next start tells
            var choices = model.Fields.First(f => f.Slug == choice.Field).Choices;
            if (held.Where(v => v.Length > 0 && !choices.Contains(v, StringComparer.Ordinal)).ToList() is { Count: > 0 } extra)
                _problems.Add($"model {model.Module}.{model.Slug}: the field '{choice.Field}' holds values that are not among its choices: "
                    + $"{string.Join(", ", extra)} (rows of the value list {choice.RecordType}, whose titles stay in {ModelLegacy.Table(choice.RecordType)}). "
                    + "The rows keep them; add them as choices of the model in the model designer.");
        }
    }
}
