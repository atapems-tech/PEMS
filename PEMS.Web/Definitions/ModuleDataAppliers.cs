namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-767: the module-as-data appliers (ADR-0017) in their one order: the record tables, the permission sets (permissions, roles,
/// default grants), the reference data, the workflows and the help articles. Each is idempotent and additive. The application runs them
/// at start; the migrator center runs them again after a package shipped definitions, so a grant, a table or a workflow that a package
/// brings takes effect at once, without a restart or a deploy.
/// </summary>
public static class ModuleDataAppliers
{
    /// <summary>Runs every applier; returns the problems they reported (each applier also logs its own).</summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        // SCRUM-38: the tables of the record types (schema mod), additive only; then the data sources and actions that name them are checked. Problems are logged, never a drop.
        problems.AddRange(await RecordSchemaApplier.ApplyAsync(services, ct));
        // SCRUM-1252: the [admin] tables of the four kinds take the definitions shipped or changed in the old tables (so the applier reads current models), then the schemas and tables of the
        // models ([module].[model], the admin module first, additive only, every change in [admin].[schema-ledger]), then once more (on the first start the [admin] tables are new)
        problems.AddRange(await PEMS.Persistence.Definitions.AdminDefinitionSync.SyncAsync(services, ct));
        problems.AddRange(await ModelSchemaApplier.ApplyAsync(services, ct));
        problems.AddRange(await PEMS.Persistence.Definitions.AdminDefinitionSync.SyncAsync(services, ct));
        // SCRUM-1260: the rollup fields of the models fill the rows that have no total yet (a rollup column the model applier just added)
        problems.AddRange(await RecordRollups.HealModelsAsync(services, ct));
        // SCRUM-1258: the permissions of the models (m.x.read, m.x.write, m.x.delete, m.x.{transition}) and of the module screens (m.s.read), additive only, none granted by default;
        // SCRUM-1270: before the permission sets, so a set can grant them to its roles
        problems.AddRange(await ModelPermissions.ApplyAsync(services, null, ct));
        // SCRUM-1000: the permission sets of the modules (permissions, roles, default grants), additive only; a grant an administrator switched off stays off
        problems.AddRange(await PermissionSetApplier.ApplyAsync(services, ct));
        // SCRUM-1001: value lists and sample rows of the modules into their record types (samples only where Definitions:Samples:Apply is true)
        problems.AddRange(await RecordReferenceDataApplier.ApplyAsync(services, ct));
        // SCRUM-999: the workflow definitions of the modules (new: published; changed: upstream draft for review)
        problems.AddRange(await PEMS.Persistence.Workflow.WorkflowDefinitionApplier.ApplyAsync(services, ct));
        // SCRUM-985: help articles and reference procedures into the Help Center (customer edits kept)
        problems.AddRange(await HelpArticleApplier.ApplyAsync(services, ct));
        return problems;
    }
}
