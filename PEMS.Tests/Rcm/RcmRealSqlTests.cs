using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.DataMigrations;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Rcm;

/// <summary>
/// On a real SQL Server (the isolated database PEMSDB_RegressionTest): the migration, which may run twice, turns text labels into fixed codes and
/// strategies of one tag into a template with an assignment; the filtered unique index of the assignments; and concurrency by a real RowVersion.
/// </summary>
public class RcmRealSqlTests
{
    private static string U() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static async Task<(EquipmentClass Class, FailureMode Mode, Project Project, Discipline Discipline)> SeedBaseAsync(PEMSDbContext ctx)
    {
        var project = new Project { ProjectName = "RCM " + U(), ProjectCode = "R" + U() };
        var discipline = new Discipline { Name = "RCM disc " + U(), Code = "D" + U() };
        var cls = new EquipmentClass { Code = "CLS_" + U(), Name = "RCM test class", IsActive = true };
        ctx.Projects.Add(project);
        ctx.Disciplines.Add(discipline);
        ctx.Set<EquipmentClass>().Add(cls);
        await ctx.SaveChangesAsync();
        var mode = new FailureMode { Code = "FM_" + U(), Name = "Legacy vibration " + U(), EquipmentClassId = cls.EquipmentClassId, IsActive = true };
        ctx.Set<FailureMode>().Add(mode);
        await ctx.SaveChangesAsync();
        return (cls, mode, project, discipline);
    }

    private static async Task<Equipment> TagAsync(PEMSDbContext ctx, Project p, Discipline d, EquipmentClass? cls)
    {
        var e = new Equipment
        {
            TagNumber = "RCM-" + U(), Name = "rcm tag", EquipmentType = "Pump", ProjectId = p.ProjectId, DisciplineId = d.DisciplineId,
            EquipmentClassId = cls?.EquipmentClassId, IsActive = true
        };
        ctx.Set<Equipment>().Add(e);
        await ctx.SaveChangesAsync();
        return e;
    }

    /// <summary>Puts the row back as it was before the migration (a text label, the default Status, an empty FamilyId).</summary>
    private static async Task<MaintenanceStrategy> LegacyStrategyAsync(PEMSDbContext ctx, Equipment e, string type, string consequence,
        string? frequency, string? failureModeCode, string? justification, bool active = true)
    {
        var s = new MaintenanceStrategy
        {
            EquipmentId = e.EquipmentId, StrategyType = type, ConsequenceCategory = consequence, Frequency = frequency,
            FailureModeCode = failureModeCode, Justification = justification, IsActive = active
        };
        ctx.Set<MaintenanceStrategy>().Add(s);
        await ctx.SaveChangesAsync();
        await ctx.Database.ExecuteSqlRawAsync(
            "UPDATE MaintenanceStrategies SET Status = N'Draft', FamilyId = '00000000-0000-0000-0000-000000000000' WHERE MaintenanceStrategyId = {0}",
            s.MaintenanceStrategyId);
        ctx.ChangeTracker.Clear();
        return s;
    }

    private static async Task RunMigrationAsync(PEMSDbContext ctx)
    {
        foreach (var sql in RcmDataMigrationSql.UpStatements)
            await ctx.Database.ExecuteSqlRawAsync(sql);
        ctx.ChangeTracker.Clear();
    }

    [Fact]
    public async Task DataMigration_ConvertsPersianLabelsToCodes_AndTagStrategiesToTemplatePlusAssignment_Idempotently()
    {
        using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();
        var (cls, mode, project, discipline) = await SeedBaseAsync(ctx);
        var e1 = await TagAsync(ctx, project, discipline, cls);
        var e2 = await TagAsync(ctx, project, discipline, cls);
        var e3 = await TagAsync(ctx, project, discipline, cls);
        var e4 = await TagAsync(ctx, project, discipline, null);

        // 1) a Persian label, a failure mode that is in the catalog, a short reason
        var s1 = await LegacyStrategyAsync(ctx, e1, "پیشگیرانه", "Operational", "روزانه", mode.Code, "کوتاه");
        // 2) breaks the safety rule: RTF with Safety, without failure mode and reason
        var s2 = await LegacyStrategyAsync(ctx, e2, "RunToFailure", "Safety", "روزانه", null, null);
        // 3) inactive, with a Persian safety label
        var s3 = await LegacyStrategyAsync(ctx, e3, "اصلاحی", "ایمنی", null, null, null, active: false);
        // 4) not classified, Economic
        var s4 = await LegacyStrategyAsync(ctx, e4, "CBM", "Economic", "Monthly", "Vibration", "OEM manual vibration limits section 4.2.");

        var p1 = new MaintenancePlan { EquipmentId = e1.EquipmentId, MaintenanceStrategyId = s1.MaintenanceStrategyId, PlanNumber = "MP-" + U(), Title = "Plan on s1", IsActive = true };
        var pMismatch = new MaintenancePlan { EquipmentId = e2.EquipmentId, MaintenanceStrategyId = s1.MaintenanceStrategyId, PlanNumber = "MP-" + U(), Title = "Mismatched plan", IsActive = true };
        ctx.Set<MaintenancePlan>().AddRange(p1, pMismatch);
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();

        await RunMigrationAsync(ctx);
        var after = await ctx.Set<MaintenanceStrategy>().AsNoTracking()
            .Where(s => new[] { s1.MaintenanceStrategyId, s2.MaintenanceStrategyId, s3.MaintenanceStrategyId, s4.MaintenanceStrategyId }.Contains(s.MaintenanceStrategyId))
            .ToDictionaryAsync(s => s.MaintenanceStrategyId);

        var a1 = after[s1.MaintenanceStrategyId];
        Assert.Equal(("Preventive", "Operational", "Daily", 1), (a1.StrategyType, a1.ConsequenceCategory, a1.Frequency, a1.DefaultIntervalDays));
        Assert.Equal(cls.EquipmentClassId, a1.EquipmentClassId);            // the class of the template comes from the class of the equipment
        Assert.Equal(mode.FailureModeId, a1.FailureModeId);                  // linked to the ISO 14224 catalog
        Assert.Equal("Active", a1.Status);
        Assert.NotNull(a1.ReviewDate);                                       // a weak reason goes to the review list at once
        Assert.NotEqual(Guid.Empty, a1.FamilyId);

        var a2 = after[s2.MaintenanceStrategyId];
        Assert.Equal(("RunToFailure", "Safety", "Draft"), (a2.StrategyType, a2.ConsequenceCategory, a2.Status)); // breaks the rule: needs a review
        Assert.Null(a2.FailureModeId);

        var a3 = after[s3.MaintenanceStrategyId];
        Assert.Equal(("Corrective", "Safety", "Retired"), (a3.StrategyType, a3.ConsequenceCategory, a3.Status));

        var a4 = after[s4.MaintenanceStrategyId];
        Assert.Equal(("CBM", "NonOperational", "Monthly", "Active"), (a4.StrategyType, a4.ConsequenceCategory, a4.Frequency, a4.Status));
        Assert.Null(a4.EquipmentClassId);

        // the ids stay, and each strategy of one tag got exactly one assignment
        var ids = new[] { s1.MaintenanceStrategyId, s2.MaintenanceStrategyId, s3.MaintenanceStrategyId, s4.MaintenanceStrategyId };
        var assignments = await ctx.Set<MaintenanceStrategyAssignment>().AsNoTracking().Where(a => ids.Contains(a.MaintenanceStrategyId)).ToListAsync();
        Assert.Equal(4, assignments.Count);
        Assert.False(assignments.Single(a => a.MaintenanceStrategyId == s3.MaintenanceStrategyId).IsActive);
        Assert.Equal(e1.EquipmentId, assignments.Single(a => a.MaintenanceStrategyId == s1.MaintenanceStrategyId).EquipmentId);

        // the plan got its assignment; a plan with other equipment (risk of issue 15) stays as it was, without one
        var planAfter = await ctx.Set<MaintenancePlan>().AsNoTracking().ToDictionaryAsync(p => p.MaintenancePlanId);
        Assert.Equal(assignments.Single(a => a.MaintenanceStrategyId == s1.MaintenanceStrategyId).MaintenanceStrategyAssignmentId,
            planAfter[p1.MaintenancePlanId].MaintenanceStrategyAssignmentId);
        Assert.Null(planAfter[pMismatch.MaintenancePlanId].MaintenanceStrategyAssignmentId);
        Assert.Equal(s1.MaintenanceStrategyId, planAfter[pMismatch.MaintenancePlanId].MaintenanceStrategyId);

        Assert.Equal(4, await ctx.Set<MaintenanceStrategyHistory>().CountAsync(h => ids.Contains(h.MaintenanceStrategyId) && h.Action == "Created"));

        // a second run adds no row, assignment or history and changes no value
        await RunMigrationAsync(ctx);
        Assert.Equal(4, await ctx.Set<MaintenanceStrategyAssignment>().CountAsync(a => ids.Contains(a.MaintenanceStrategyId)));
        Assert.Equal(4, await ctx.Set<MaintenanceStrategyHistory>().CountAsync(h => ids.Contains(h.MaintenanceStrategyId) && h.Action == "Created"));
        var again = await ctx.Set<MaintenanceStrategy>().AsNoTracking().SingleAsync(s => s.MaintenanceStrategyId == s2.MaintenanceStrategyId);
        Assert.Equal("Draft", again.Status);
    }

    [Fact]
    public async Task DryRunReportSql_IsReadOnly_AndExecutesAgainstTheRealSchema()
    {
        using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();
        var before = await ctx.Set<MaintenanceStrategy>().CountAsync();

        var connection = ctx.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = await File.ReadAllTextAsync(Path.Combine(SupportedReleases.RepoRoot(), "scripts", "rcm", "rcm-dry-run-report.sql"));
        await using var reader = await command.ExecuteReaderAsync();
        var rows = 0;
        while (await reader.ReadAsync()) rows++;

        Assert.True(rows >= 10);
        await connection.CloseAsync();
        Assert.Equal(before, await ctx.Set<MaintenanceStrategy>().CountAsync());
    }

    [Fact]
    public async Task ActiveAssignmentUniqueness_IsEnforcedByTheDatabase_ButRetiredDuplicatesAreAllowed()
    {
        using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();
        var (cls, mode, project, discipline) = await SeedBaseAsync(ctx);
        var tag = await TagAsync(ctx, project, discipline, cls);
        var s = new MaintenanceStrategy { EquipmentClassId = cls.EquipmentClassId, FailureModeId = mode.FailureModeId, FailureModeCode = mode.Code, StrategyType = "Preventive", ConsequenceCategory = "Operational", Status = "Active" };
        ctx.Set<MaintenanceStrategy>().Add(s);
        await ctx.SaveChangesAsync();

        ctx.Set<MaintenanceStrategyAssignment>().Add(new MaintenanceStrategyAssignment { MaintenanceStrategyId = s.MaintenanceStrategyId, EquipmentId = tag.EquipmentId });
        await ctx.SaveChangesAsync();

        ctx.Set<MaintenanceStrategyAssignment>().Add(new MaintenanceStrategyAssignment { MaintenanceStrategyId = s.MaintenanceStrategyId, EquipmentId = tag.EquipmentId, IsActive = false, Status = "Retired" });
        await ctx.SaveChangesAsync(); // a closed record is allowed

        ctx.Set<MaintenanceStrategyAssignment>().Add(new MaintenanceStrategyAssignment { MaintenanceStrategyId = s.MaintenanceStrategyId, EquipmentId = tag.EquipmentId });
        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
    }
}
