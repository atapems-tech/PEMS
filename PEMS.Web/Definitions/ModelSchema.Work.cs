using System.Data.Common;
using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

public static partial class ModelSchemaApplier
{
    /// <summary>One run over the modules: what is planned, what was done and what went wrong. A plan (dry run) changes nothing.</summary>
    private sealed class Work(IServiceProvider services, PEMSDbContext db, bool dryRun, CancellationToken ct)
    {
        private readonly List<string> _problems = [];
        private readonly List<SchemaChange> _planned = [];
        private readonly List<SchemaResult> _done = [], _ledger = [];
        private int _applied;
        private bool? _canCreateSchema;   // asked once, only when a schema is missing

        public async Task<SchemaRun> RunAsync(IReadOnlyList<string> modules, IReadOnlyList<IGrouping<string, ModelTable>> models, string actor, int? changeSet,
            ILogger? log)
        {
            foreach (var module in modules)
            {
                if (await SchemaAsync(module) is not { } exists) continue;
                foreach (var model in models.FirstOrDefault(g => g.Key == module) ?? Enumerable.Empty<ModelTable>()) await ModelAsync(model, exists);
                _done.AddRange(_ledger);
                // per module: the admin module's ledger table exists after its own first pass
                if (!dryRun) await WriteLedgerAsync(db, _ledger, actor, changeSet, _problems, ct);
            }
            if (_applied > 0) log?.LogInformation("Models: {Modules} modules, {Changes} schema changes applied.", modules.Count, _applied);
            if (!dryRun) foreach (var p in _problems) log?.LogError("Model schema problem: {Problem}", p);
            return new SchemaRun(_planned, _done, _problems);
        }

        // whether the schema of the module was there before; null when it is missing and cannot be made
        private async Task<bool?> SchemaAsync(string module)
        {
            var schema = new SchemaChange("create-schema", module, null, ModelSql.Name(module), ModelSql.EnsureSchema(module));
            var exists = Convert.ToInt32(await RecordDb.ScalarAsync(db, "SELECT CASE WHEN SCHEMA_ID(@p0) IS NULL THEN 0 ELSE 1 END;", [module], ct),
                CultureInfo.InvariantCulture) == 1;
            if (exists) return true;
            _canCreateSchema ??= await CanCreateSchemaAsync(db, ct);
            if (_canCreateSchema == false) { _problems.Add($"create-schema {ModelSql.Name(module)}: {ModelSql.NoSchemaRight}"); return null; }
            _planned.Add(schema);
            if (dryRun) return false;
            if (!await ModelSchemaApplier.RunAsync(db, schema, 0, _ledger, _problems, ct)) return null;
            _applied++;
            return false;
        }

        private async Task ModelAsync(ModelTable read, bool schemaExists)
        {
            if (read.Adopted && read.Fields.Count == 0) return;   // no table of its own; And no column of its own in the old one
            var where = $"model {read.Module}.{read.Slug}";
            if (await ReadingAsync(where, () => PlacedAsync(services, db, read, ct)) is not { Ok: true, Found: { } model }) return;
            if (model.Adopted && model.Store is null && services.GetService<EntityCatalog>() is not null)
            {
                _problems.Add($"model {model.Module}.{model.Slug}: its table or an old column it names is not found, so its new fields have no column."
                    + $" | مدل {model.Module}.{model.Slug}: جدول یا ستون پیشینی که نام می‌برد پیدا نشد، پس فیلدهای تازه‌اش ستونی ندارند.");
                return;
            }
            var (found, existing) = schemaExists || model.Adopted ? await ReadingAsync(where, () => ReadAsync(db, model, ct)) : (true, null);
            if (found && model.Legacy is { } legacy) (found, existing) = await MoveAsync(model, legacy, existing, where);
            if (!found || !await ChangeAsync(model, existing) || existing is null) return;
            foreach (var choice in ModelSchemaPlanner.Fills(model, existing)) await FillAsync(model, choice, existing);
            if (dryRun) return;
            foreach (var choice in ModelSchemaPlanner.Fills(model, existing)) await ReportHeldAsync(model, choice);
        }

        // what a question to the database answers; a refusal of the database is a problem of this model only
        private async Task<(bool Ok, T? Found)> ReadingAsync<T>(string where, Func<Task<T>> read)
        {
            try { return (true, await read()); }
            catch (DbException ex) { _problems.Add($"{where}: {ex.Message}"); return (false, default); }
        }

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

        private async Task<bool> AllAsync(IReadOnlyList<SchemaChange> changes, ModelTable model)
        {
            var (ok, count) = await RunAllAsync(db, changes, model.Version, _ledger, _problems, ct);
            _applied += count;
            return ok;
        }

        // the planned changes of the table; false when they wait, so nothing after them runs
        private async Task<bool> ChangeAsync(ModelTable model, ExistingTable? existing)
        {
            var (changes, refused) = ModelSchemaPlanner.Plan(model, existing);
            _problems.AddRange(refused);
            // without the right to alter the old table a new field waits and the model works on without it; a type change is refused with its publish
            if (model.Adopted && changes.Count > 0 && !await MayAlterAsync(db, model.Table, ct))
            {
                if (changes.All(c => c.Change == "add-column" && c.Refusal is null))
                    { _problems.Add($"model {model.Module}.{model.Slug}: {ModelSql.NoAlterRight(model.Table)}"); return false; }
                changes = [changes[0] with { Refusal = ModelSql.NoAlterRight(model.Table) }];
            }
            _planned.AddRange(changes);
            if (dryRun) return true;
            // a type change is done whole or not at all
            if (changes.Any(c => c.Change == "rename-column" || c.Change == "fill-column" || c.Change == "add-default" || c.Refusal is not null))
                _applied += (await RunAllAsync(db, changes, model.Version, _ledger, _problems, ct)).Applied;
            else
                foreach (var change in changes)
                    if (await ModelSchemaApplier.RunAsync(db, change, model.Version, _ledger, _problems, ct)) _applied++;
                    else if (change.Change == "create-table") break;
            return true;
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
                    + $"{string.Join(", ", extra)} (rows of the value list {choice.RecordType}, whose titles stay in {RecordSql.Quoted(choice.RecordType)}). "
                    + "The rows keep them; add them as choices of the model in the model designer.");
        }
    }
}
