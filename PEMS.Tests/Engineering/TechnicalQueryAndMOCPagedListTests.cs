using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Engineering;

/// <summary>
/// The paged lists of technical queries and changes, checked with the same query on the DbContext as the list runs.
/// </summary>
public class TechnicalQueryAndMOCPagedListTests
{
    private static async Task<(Project project, Discipline discipline)> SeedProjectAndDisciplineAsync(
        PEMS.Persistence.Context.PEMSDbContext ctx, string tag)
    {
        var project = new Project { ProjectName = $"TQMOC Test {tag}", ProjectCode = $"TQM{tag}{Guid.NewGuid():N}".Substring(0, 8) };
        var discipline = new Discipline { Name = $"TQMOC Disc {tag}", Code = $"TQD{tag}{Guid.NewGuid():N}".Substring(0, 6) };
        ctx.Projects.Add(project);
        ctx.Disciplines.Add(discipline);
        await ctx.SaveChangesAsync();
        return (project, discipline);
    }

    // ===================== MOC =====================

    [Fact]
    public async Task MOC_ReturnsStableDisjointPages_TotalCountIndependentOfPageSize()
    {
        using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();
        var (project, discipline) = await SeedProjectAndDisciplineAsync(ctx, "D");

        for (var i = 0; i < 25; i++)
            ctx.Set<MOC>().Add(new MOC
            {
                MOCNumber = $"MOC-D-{i:00}-{Guid.NewGuid():N}".Substring(0, 15),
                ProjectId = project.ProjectId,
                DisciplineId = discipline.DisciplineId,
                Title = $"Change {i}",
                RequestedDate = DateTime.Now.AddMinutes(-i),
                IsActive = true
            });
        await ctx.SaveChangesAsync();

        var baseQuery = ctx.Set<MOC>().AsNoTracking().Where(x => x.IsActive && x.ProjectId == project.ProjectId);

        var totalCount = await baseQuery.CountAsync();
        var page1 = await baseQuery.OrderByDescending(x => x.RequestedDate).ThenByDescending(x => x.MOCId).Skip(0).Take(20).Select(x => x.MOCId).ToListAsync();
        var page2 = await baseQuery.OrderByDescending(x => x.RequestedDate).ThenByDescending(x => x.MOCId).Skip(20).Take(20).Select(x => x.MOCId).ToListAsync();

        Assert.Equal(25, totalCount);
        Assert.Equal(20, page1.Count);
        Assert.Equal(5, page2.Count);
        Assert.Equal(25, page1.Concat(page2).Distinct().Count());
    }

    [Fact]
    public async Task MOC_RiskLevelFilter_ExecutesServerSide()
    {
        using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();
        var (project, discipline) = await SeedProjectAndDisciplineAsync(ctx, "E");

        ctx.Set<MOC>().Add(new MOC { MOCNumber = $"MOC-E1-{Guid.NewGuid():N}".Substring(0, 15), ProjectId = project.ProjectId, DisciplineId = discipline.DisciplineId, Title = "High risk", RiskLevel = "High", IsActive = true });
        ctx.Set<MOC>().Add(new MOC { MOCNumber = $"MOC-E2-{Guid.NewGuid():N}".Substring(0, 15), ProjectId = project.ProjectId, DisciplineId = discipline.DisciplineId, Title = "Low risk", RiskLevel = "Low", IsActive = true });
        await ctx.SaveChangesAsync();

        var result = await ctx.Set<MOC>().AsNoTracking()
            .Where(x => x.IsActive && x.ProjectId == project.ProjectId && x.RiskLevel == "High")
            .ToListAsync();

        Assert.Single(result);
        Assert.Equal("High", result[0].RiskLevel);
    }

    [Fact]
    public async Task PageSize_InvalidValue_NormalizesToDefault()
    {
        Assert.Equal(DataGridPageSize.Default, DataGridPageSize.Normalize(999999));
        Assert.Equal(DataGridPageSize.Default, DataGridPageSize.Normalize(10));
        Assert.Equal(20, DataGridPageSize.Normalize(20));
    }
}
