using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Assets;

/// <summary>
/// SCRUM-1250 (ERP round 1): the one operation of the area Instrument that is still code: the calibration work order (the next work-order number, the new work order and the start of its lifecycle).
/// It goes when the work order is a model with its flow. Everything else of the instrument passport is the models assets.instrument, assets.calibration, assets.alarm, assets.cause-effect and
/// assets.control-loop. The controller checked no module permission, so the operation carries none (signed-in users only, as before).
/// </summary>
public sealed class InstrumentFunctions(PEMSDbContext context, INumberingService numbering, ICurrentUserService currentUser, IWorkOrderLifecycleService? workOrderLifecycle = null)
{
    private async Task<int?> EmployeeIdAsync()
    {
        if (!currentUser.UserId.HasValue) return null;
        return await context.Users.Where(u => u.Id == currentUser.UserId.Value).Select(u => u.EmployeeId).FirstOrDefaultAsync();
    }

    [PEMS.Application.Common.PemsOperation("Instrument", "GenerateCalibrationWorkOrder")]
    public async Task<(bool Success, string? Error)> GenerateCalibrationWorkOrderAsync(int instrumentId)
    {
        var instrument = await context.Instruments.Include(x => x.Equipment).FirstOrDefaultAsync(x => x.InstrumentId == instrumentId);
        if (instrument == null) return (false, "Inst_Err_InstrumentNotFound");

        var workOrderNumber = await numbering.GetNextNumberAsync("WorkOrder");
        await context.WorkOrders.AddAsync(new WorkOrder
        {
            EquipmentId = instrument.EquipmentId, WorkOrderNumber = workOrderNumber, WorkOrderType = "Preventive", Priority = "Medium", Status = "Open",
            Description = $"Calibration due for instrument {instrument.Equipment?.TagNumber}", IsActive = true, CreatedDate = DateTime.Now
        });
        await context.SaveChangesAsync();

        // Phase 3B: the generated work order becomes governed (origin snapshot of the user and the start of its lifecycle); without a binding it is inert
        if (workOrderLifecycle != null)
        {
            var (ok, govError, _) = await workOrderLifecycle.GovernPendingNewAsync(new PEMS.Application.DTOs.WorkOrderActor(await EmployeeIdAsync(), currentUser.Roles));
            if (!ok) return (false, govError);
        }
        return (true, null);
    }
}
