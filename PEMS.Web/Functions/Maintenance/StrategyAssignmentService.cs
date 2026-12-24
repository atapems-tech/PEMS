using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Maintenance;

/// <summary>پروژکشن مشترک «هویت تجهیز» (تگ، نام، کلاس، ناحیه/واحد، بحرانی‌بودن) برای همه‌ی صفحه‌ها.</summary>
public static class EquipmentIdentityProjection   // SCRUM-1319: public, the coverage of the function home (PEMS.Web) reads it too
{
    public static IQueryable<EquipmentIdentityDto> Project(PEMSDbContext ctx, IQueryable<Equipment> query)
        => query.Select(e => new EquipmentIdentityDto
        {
            EquipmentId = e.EquipmentId,
            Tag = e.TagNumber,
            Name = e.Name,
            EquipmentClassId = e.EquipmentClassId,
            EquipmentClassName = e.EquipmentClassRef != null ? e.EquipmentClassRef.Name : null,
            EquipmentClassCode = e.EquipmentClassRef != null ? e.EquipmentClassRef.Code : null,
            Area = e.FunctionalLocationRef != null && e.FunctionalLocationRef.Area != null ? e.FunctionalLocationRef.Area : e.Area,
            Unit = e.FunctionalLocationRef != null ? e.FunctionalLocationRef.Unit : null,
            CriticalityClass = ctx.EquipmentCriticalities
                .Where(c => c.IsActive && c.EquipmentId == e.EquipmentId)
                .Select(c => c.CriticalityClass).FirstOrDefault() ?? RcmCodes.Criticality.Unrated
        });
}

/// <summary>SCRUM-1350: the assignment is the model maintenance.strategy-assignment; what is left here is the identity of a tag for the work order page (PEMS.Web/Functions/Work/WorkOrderDetails.cs)
/// and goes with it.</summary>
public class StrategyAssignmentService(PEMSDbContext context) : IStrategyAssignmentService
{
    public Task<EquipmentIdentityDto?> GetEquipmentIdentityAsync(int equipmentId)
        => EquipmentIdentityProjection.Project(context, context.Equipments.AsNoTracking().Where(e => e.EquipmentId == equipmentId))
            .FirstOrDefaultAsync();
}
