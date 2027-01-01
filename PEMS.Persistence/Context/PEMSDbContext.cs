using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PEMS.Domain.Entities;
using PEMS.Persistence.Configurations;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Context;

public partial class PEMSDbContext
    : IdentityDbContext<ApplicationUser, ApplicationRole, int>
{
    /// <summary>Assembly that holds the migrations (project PEMS.Migrations), so this assembly changes only with its own code.</summary>
    public const string MigrationsAssemblyName = "PEMS.Migrations";

    public PEMSDbContext(DbContextOptions<PEMSDbContext> options) : base(options) { }

    /// <summary>Points every relational provider configuration (host, tests, tools) at the migrations assembly unless the caller already chose one, so a
    /// plain UseSqlServer(...) finds the migrations and no call site has to know where they live.</summary>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        var relational = optionsBuilder.Options.Extensions.OfType<RelationalOptionsExtension>().FirstOrDefault();
        if (relational is { MigrationsAssembly: null })
            ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(relational.WithMigrationsAssembly(MigrationsAssemblyName));
    }

    public DbSet<AuditLog> AuditLogs { get; set; }
    public DbSet<DatabaseUpdateRun> DatabaseUpdateRuns { get; set; }
    public DbSet<IdempotentRequest> IdempotentRequests { get; set; }
    public DbSet<LicenseSealRecord> LicenseSeals { get; set; }
    public DbSet<LicenseEventRecord> LicenseEvents { get; set; }
    public DbSet<Permission> Permissions { get; set; }
    public DbSet<RolePermissionGrant> RolePermissionGrants { get; set; }
    public DbSet<RoleAssignment> RoleAssignments { get; set; }
    public DbSet<AuthorizationAuditLog> AuthorizationAuditLogs { get; set; }

    public DbSet<Position> Positions { get; set; }
    public DbSet<SoDPolicy> SoDPolicies { get; set; }

    public DbSet<NavigationVisibilityOverride> NavigationVisibilityOverrides { get; set; }
    public DbSet<DefinitionGrant> DefinitionGrants { get; set; }
    public DbSet<ReferenceDataRowState> ReferenceDataRowStates { get; set; }
    public DbSet<AppliedPackage> AppliedPackages { get; set; }
    public DbSet<GridSavedView> GridSavedViews { get; set; }

    public DbSet<NavigationMenuItem> NavigationMenuItems { get; set; }
    public DbSet<Document> Documents { get; set; }

    // "LegacyUsers", because Users of IdentityUserContext holds the accounts; the table is still "Users" (ToTable in the configuration).
    public DbSet<User> LegacyUsers { get; set; }
    public DbSet<Discipline> Disciplines { get; set; }

    public DbSet<PEMS.Domain.Entities.Definitions.Definition> Definitions { get; set; }
    public DbSet<PEMS.Domain.Entities.Definitions.DefinitionVersion> DefinitionVersions { get; set; }
    public DbSet<PEMS.Domain.Entities.Definitions.DefinitionReference> DefinitionReferences { get; set; }
    public DbSet<PEMS.Domain.Entities.Definitions.DefinitionStamp> DefinitionStamps { get; set; }
    public DbSet<Department> Departments { get; set; }
    public DbSet<Project> Projects { get; set; }
    public DbSet<Employee> Employees { get; set; }
    public DbSet<DocumentAttachment> DocumentAttachments { get; set; }

    public DbSet<NumberingSequence> NumberingSequences { get; set; }

    public DbSet<NumberingScheme> NumberingSchemes { get; set; }

    public DbSet<WebAuthnCredential> WebAuthnCredentials { get; set; }

    public DbSet<Finding> Findings { get; set; }

    public DbSet<StorageProvider> StorageProviders { get; set; }
    public DbSet<StorageRoute> StorageRoutes { get; set; }

    public DbSet<EmployeeAssignment> EmployeeAssignments { get; set; }

    // The tables of the approvals before the flows of the models: kept to be read (their approvals moved, ModelFlowCutover). Nothing starts or decides in them.
    public DbSet<WorkflowDefinition> WorkflowDefinitions { get; set; }
    public DbSet<WorkflowVersion> WorkflowVersions { get; set; }
    public DbSet<WorkflowStage> WorkflowStages { get; set; }
    public DbSet<WorkflowTransition> WorkflowTransitions { get; set; }
    public DbSet<WorkflowInstance> WorkflowInstances { get; set; }
    public DbSet<WorkflowInstanceStage> WorkflowInstanceStages { get; set; }
    public DbSet<WorkflowInstanceStageCandidate> WorkflowInstanceStageCandidates { get; set; }
    public DbSet<WorkflowActorResponsibility> WorkflowActorResponsibilities { get; set; }
    public DbSet<WorkflowActorResponsibilityPosition> WorkflowActorResponsibilityPositions { get; set; }
    public DbSet<WorkflowHistory> WorkflowHistories { get; set; }
    public DbSet<WorkflowBinding> WorkflowBindings { get; set; }
    public DbSet<KnowledgeBaseEntry> KnowledgeBaseEntries { get; set; }

    public DbSet<Tag> Tags { get; set; }

    public DbSet<Letter> Letters { get; set; }
    public DbSet<Notification> Notifications { get; set; }

    /// <summary>The security events of administrator recovery; rows are only added.</summary>
    public DbSet<SecurityEvent> SecurityEvents { get; set; }

    /// <summary>The one-time recovery codes of administrators; only hashes, rows are only added.</summary>
    public DbSet<AdminRecoveryCode> AdminRecoveryCodes { get; set; }

    /// <summary>Replaced password hashes for the password-history rule; hashes only.</summary>
    public DbSet<PasswordHistoryEntry> PasswordHistory { get; set; }

    /// <summary>The rows of the table a definition names; null when the word stands for none.</summary>
    public virtual Task<TableRows?> TableAsync(string? name, CancellationToken ct = default) => SqlTableRows.OfAsync(this, name, ct);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // One IEntityTypeConfiguration<T> per entity in PEMS.Persistence/Configurations. What stands in ContextModel runs last.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PEMSDbContext).Assembly);
        ContextModel.Apply(modelBuilder);
        ModelSeed.Apply(modelBuilder);
    }
}
