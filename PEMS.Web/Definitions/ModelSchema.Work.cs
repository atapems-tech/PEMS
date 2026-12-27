using System.Data.Common;
using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

public static partial class ModelSchemaApplier
{
    /// <summary>One run over the modules: what is planned, what was done and what went wrong. A plan (dry run) changes nothing.</summary>
    private sealed partial class Work(IServiceProvider services, PEMSDbContext db, bool dryRun, CancellationToken ct)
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
                _problems.Add(EngineBoth("model.modelItsTableOrOld", model.Module, model.Slug));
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

    }
}
