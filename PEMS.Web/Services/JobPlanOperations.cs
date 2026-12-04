using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Services;

/// <summary>SCRUM-711: the class choices of the job plan forms, read from the context (the list and head are entity grids and the material choices entity-options since SCRUM-1127).</summary>
public sealed class JobPlanOperations(PEMSDbContext context) : IJobPlanOperations
{
    private static string S(int id) => id.ToString(CultureInfo.InvariantCulture);

    public async Task<List<ReportChoiceRow>> EquipmentClassChoicesAsync() => (await context.EquipmentClasses.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.EquipmentClassId, x.Name, x.Code }).ToListAsync()).Select(x => new ReportChoiceRow(S(x.EquipmentClassId), x.Code + " " + x.Name)).ToList();
}
