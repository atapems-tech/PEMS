using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Assets;

public sealed record MechanicalCountsRow(int Total, int Rotating, int Static, int Unclassified);

public sealed record MechanicalEquipmentHeadRow(int Id, string TagNumber, string EquipmentType, string EquipmentTag, string Manufacturer, string Model, string Material, string DesignPressure, string DesignTemperature,
    string OperatingPressure, string OperatingTemperature, string Description, bool IsActive, string SubType, int? EquipmentId = null);   // SCRUM-891: the equipment record links to its passport

public sealed record RotatingEquipmentRow(int Id, string EquipmentType, string FlowRate, string Head, string SpeedRPM, string PowerKW, string DriverType, string BearingType, string LubricationType, string Description);

public sealed record StaticEquipmentRow(int Id, string EquipmentType, string Volume, string DesignPressure, string DesignTemperature, string Material, string Orientation, string CodeStandard, string Description);

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module assets: the operations of the area MechanicalEquipment, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-727: the write commands of MechanicalEquipmentController, the logic moved without change (see <see cref="IMechanicalEquipmentOperations"/>).
/// Contract: The mechanical equipment passport as operations (SCRUM-727): the passport head and its rotating or static sub-class (View), the classification as rotating or static (exactly one of the two, checked here, not by a database rule). The active switch is the entity.toggle definition (SCRUM-1169). The list, the create and the edit are entity definitions. The controller checked no module permission, so the operations carry none (signed-in users only, as before).
/// </summary>
public sealed class MechanicalEquipmentFunctions(PEMSDbContext context)
{
    [PEMS.Application.Common.PemsOperation("MechanicalEquipment", "Counts")]
    public async Task<List<MechanicalCountsRow>> CountsAsync()
    {
        var total = await context.MechanicalEquipments.CountAsync(x => x.IsActive);
        var rotating = await context.RotatingEquipments.Where(x => x.IsActive).Select(x => x.MechanicalEquipmentId).Distinct().CountAsync();
        var isStatic = await context.StaticEquipments.Where(x => x.IsActive).Select(x => x.MechanicalEquipmentId).Distinct().CountAsync();
        return [new(total, rotating, isStatic, Math.Max(0, total - rotating - isStatic))];
    }

    [PEMS.Application.Common.PemsOperation("MechanicalEquipment", "Head")]
    public async Task<List<MechanicalEquipmentHeadRow>> HeadAsync(int id)
    {
        var m = await context.MechanicalEquipments.AsNoTracking().Include(x => x.Equipment).FirstOrDefaultAsync(x => x.MechanicalEquipmentId == id);
        if (m == null) return [];
        var rotating = await context.RotatingEquipments.AnyAsync(x => x.MechanicalEquipmentId == id && x.IsActive);
        var isStatic = await context.StaticEquipments.AnyAsync(x => x.MechanicalEquipmentId == id && x.IsActive);
        return [new(m.MechanicalEquipmentId, m.TagNumber, m.EquipmentType, m.Equipment?.TagNumber ?? "", m.Manufacturer ?? "", m.Model ?? "", m.Material ?? "", m.DesignPressure?.ToString() ?? "", m.DesignTemperature?.ToString() ?? "",
            m.OperatingPressure?.ToString() ?? "", m.OperatingTemperature?.ToString() ?? "", m.Description ?? "", m.IsActive, rotating ? "Rotating" : isStatic ? "Static" : "Unclassified", m.EquipmentId)];
    }

    [PEMS.Application.Common.PemsOperation("MechanicalEquipment", "Rotating")]
    public async Task<List<RotatingEquipmentRow>> RotatingAsync(int id)
        => await context.RotatingEquipments.AsNoTracking().Where(x => x.MechanicalEquipmentId == id && x.IsActive)
            .Select(r => new RotatingEquipmentRow(r.MechanicalEquipmentId, r.EquipmentType, r.FlowRate.ToString() ?? "", r.Head.ToString() ?? "", r.SpeedRPM.ToString() ?? "", r.PowerKW.ToString() ?? "", r.DriverType ?? "", r.BearingType ?? "", r.LubricationType ?? "", r.Description ?? "")).ToListAsync();

    [PEMS.Application.Common.PemsOperation("MechanicalEquipment", "Static")]
    public async Task<List<StaticEquipmentRow>> StaticAsync(int id)
        => await context.StaticEquipments.AsNoTracking().Where(x => x.MechanicalEquipmentId == id && x.IsActive)
            .Select(r => new StaticEquipmentRow(r.MechanicalEquipmentId, r.EquipmentType, r.Volume.ToString() ?? "", r.DesignPressure.ToString() ?? "", r.DesignTemperature.ToString() ?? "", r.Material ?? "", r.Orientation ?? "", r.CodeStandard ?? "", r.Description ?? "")).ToListAsync();

    // the optional sub-class: exactly one of Rotating and Static (a service-level rule, not a database constraint), the same XOR as the Finding design
    [PEMS.Application.Common.PemsOperation("MechanicalEquipment", "ClassifyRotating")]
    public async Task<(bool Success, string? Error)> ClassifyRotatingAsync(int mechanicalEquipmentId, string equipmentType, decimal? flowRate = null, decimal? head = null, int? speedRPM = null, decimal? powerKW = null,
        string? driverType = null, string? bearingType = null, string? lubricationType = null, string? description = null)
    {
        if (!await context.MechanicalEquipments.AnyAsync(x => x.MechanicalEquipmentId == mechanicalEquipmentId)) return (false, "Mech_Err_NotFound");
        if (await context.StaticEquipments.AnyAsync(x => x.MechanicalEquipmentId == mechanicalEquipmentId))
            return (false, "Mech_Err_AlreadyStatic");

        var rotating = await context.RotatingEquipments.FirstOrDefaultAsync(x => x.MechanicalEquipmentId == mechanicalEquipmentId);
        if (rotating == null)
        {
            rotating = new RotatingEquipment { MechanicalEquipmentId = mechanicalEquipmentId, CreatedDate = DateTime.Now, IsActive = true };
            await context.RotatingEquipments.AddAsync(rotating);
        }
        rotating.EquipmentType = string.IsNullOrWhiteSpace(equipmentType) ? rotating.EquipmentType : equipmentType.Trim();
        rotating.FlowRate = flowRate;
        rotating.Head = head;
        rotating.SpeedRPM = speedRPM;
        rotating.PowerKW = powerKW;
        rotating.DriverType = driverType;
        rotating.BearingType = bearingType;
        rotating.LubricationType = lubricationType;
        rotating.Description = description;
        await context.SaveChangesAsync();
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("MechanicalEquipment", "ClassifyStatic")]
    public async Task<(bool Success, string? Error)> ClassifyStaticAsync(int mechanicalEquipmentId, string equipmentType, decimal? volume = null, decimal? designPressure = null, decimal? designTemperature = null,
        string? material = null, string? orientation = null, string? codeStandard = null, string? description = null)
    {
        if (!await context.MechanicalEquipments.AnyAsync(x => x.MechanicalEquipmentId == mechanicalEquipmentId)) return (false, "Mech_Err_NotFound");
        if (await context.RotatingEquipments.AnyAsync(x => x.MechanicalEquipmentId == mechanicalEquipmentId))
            return (false, "Mech_Err_AlreadyRotating");

        var staticEq = await context.StaticEquipments.FirstOrDefaultAsync(x => x.MechanicalEquipmentId == mechanicalEquipmentId);
        if (staticEq == null)
        {
            staticEq = new StaticEquipment { MechanicalEquipmentId = mechanicalEquipmentId, CreatedDate = DateTime.Now, IsActive = true };
            await context.StaticEquipments.AddAsync(staticEq);
        }
        staticEq.EquipmentType = string.IsNullOrWhiteSpace(equipmentType) ? staticEq.EquipmentType : equipmentType.Trim();
        staticEq.Volume = volume;
        staticEq.DesignPressure = designPressure;
        staticEq.DesignTemperature = designTemperature;
        staticEq.Material = material;
        staticEq.Orientation = orientation;
        staticEq.CodeStandard = codeStandard;
        staticEq.Description = description;
        await context.SaveChangesAsync();
        return (true, null);
    }
}
