using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Services;

/// <summary>SCRUM-711: the class and material choices of the job plan forms, read from the context (the list and head are entity grids since SCRUM-1127).</summary>
public sealed class JobPlanOperations(PEMSDbContext context) : IJobPlanOperations
{
    private static string S(int id) => id.ToString(CultureInfo.InvariantCulture);

    public async Task<List<ReportChoiceRow>> EquipmentClassChoicesAsync() => (await context.EquipmentClasses.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.EquipmentClassId, x.Name, x.Code }).ToListAsync()).Select(x => new ReportChoiceRow(S(x.EquipmentClassId), x.Code + " " + x.Name)).ToList();
    public async Task<List<ReportChoiceRow>> MaterialChoicesAsync() => (await context.MaterialItems.AsNoTracking().Where(x => x.IsActive && x.IsStockItem).OrderBy(x => x.MaterialCode).Select(x => new { x.MaterialItemId, x.MaterialCode, x.Description }).ToListAsync()).Select(x => new ReportChoiceRow(S(x.MaterialItemId), x.MaterialCode + " " + x.Description)).ToList();
}
