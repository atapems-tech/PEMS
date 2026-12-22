using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Assets;

public sealed record InstrumentListRow(int Id, string EquipmentTag, string Manufacturer, string Model, string InstrumentType, string LoopNumber, string System, DateTime? LastCalibrationDate, DateTime? NextCalibrationDue, string CalibrationStatus);

public sealed record InstrumentCountsRow(int Total, int Overdue, int DueSoon, int Ok, int Unknown);

public sealed record InstrumentHeadRow(int Id, string EquipmentTag, string InstrumentType, string LoopNumber, string System, string SignalClass, string ProcessVariable, string Range, string Unit, string SignalType, string Accuracy,
    string CurrentStatus, string CalibrationStatus, int? CalibrationInterval, DateTime? LastCalibrationDate, DateTime? NextCalibrationDue, bool IsActive, DateTime? LatestMaintenanceDate, string LatestMaintenance,
    // SCRUM-891: the baseline passport header also showed the equipment, the electrical, hazardous-area and wiring data and the setpoints
    int EquipmentId = 0, string EquipmentName = "", string Manufacturer = "", string Model = "", string Description = "", string OutputSignal = "", string PowerSupply = "", string Communication = "", string IpRating = "", string ProcessConnection = "", string ElectricalConnection = "", string HazardousArea = "", string ExProtection = "", string Zone = "", string GasGroup = "", string TempClass = "", string FailAction = "", string Sil = "", string JunctionBox = "", string MarshallingCabinet = "", string CableNumber = "", string BarrierRelay = "", string IoCardChannel = "", string SystemCabinet = "", string Setpoints = "");

public sealed record InstrumentCalibrationRow(int Id, DateTime CalibrationDate, string CalibrationType, string StandardReference, string AsFound, string AsLeft, string Result, string Technician, string CertificateNo, DateTime? NextDue, string Remarks);

public sealed record InstrumentCauseEffectRow(int Id, string AlarmTag, string Cause, string Effect, string ActionType, string TripSignal);

/// <summary>
/// SCRUM-1323 (W2-M): in the named-function home of the module assets: the operations of the area Instrument, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-708: the instrument passport, the logic of InstrumentController moved without change (see <see cref="IInstrumentOperations"/>).
/// Contract: The instrument passport as operations (SCRUM-708): the list, the passport head and its calibrations and cause and effect (reads; the alarm, control loop and IO point lists and the active switch are entity definitions, SCRUM-1156); the calibration, alarm, cause and effect and control loop commands (append-only calibrations cache the due dates on the instrument); and the two commands that make another record from the passport: a work request from a cause and effect and a calibration work order. The controller checked no module permission, so the operations carry none (signed-in users only, as before). Create and edit are entity definitions.
/// </summary>
public sealed class InstrumentFunctions(PEMSDbContext context, IInstrumentService instruments, IRecordCreator records, INumberingService numbering, ICurrentUserService currentUser,
    IWorkOrderLifecycleService? workOrderLifecycle = null)
{
    private const int RowLimit = 5000;

    // Overdue when the due date has passed, DueSoon within the next 30 days, Unknown when no due date is recorded (never guessed)
    private static string CalibrationStatus(DateTime? nextDue)
    {
        if (!nextDue.HasValue) return "Unknown";
        if (nextDue.Value.Date < DateTime.Today) return "Overdue";
        if (nextDue.Value.Date <= DateTime.Today.AddDays(30)) return "DueSoon";
        return "OK";
    }

    private async Task<int?> EmployeeIdAsync()
    {
        if (!currentUser.UserId.HasValue) return null;
        return await context.Users.Where(u => u.Id == currentUser.UserId.Value).Select(u => u.EmployeeId).FirstOrDefaultAsync();
    }

    // ---- reads
    [PEMS.Application.Common.PemsOperation("Instrument", "List")]
    public async Task<List<InstrumentListRow>> ListAsync()
        => (await instruments.GetListAsync(1, RowLimit, null, null)).Items
            .Select(i => new InstrumentListRow(i.InstrumentId, i.TagNumber, i.Manufacturer ?? "", i.Model ?? "", i.InstrumentType, i.LoopNumber ?? "", i.System ?? "", i.LastCalibrationDate, i.NextCalibrationDue, i.CalibrationStatus)).ToList();

    [PEMS.Application.Common.PemsOperation("Instrument", "Counts")]
    public async Task<List<InstrumentCountsRow>> CountsAsync()
    {
        var rows = await ListAsync();
        return [new(rows.Count, rows.Count(r => r.CalibrationStatus == "Overdue"), rows.Count(r => r.CalibrationStatus == "DueSoon"), rows.Count(r => r.CalibrationStatus == "OK"), rows.Count(r => r.CalibrationStatus == "Unknown"))];
    }

    [PEMS.Application.Common.PemsOperation("Instrument", "Head")]
    public async Task<List<InstrumentHeadRow>> HeadAsync(int id)
    {
        var i = await context.Instruments.AsNoTracking().Include(x => x.Equipment).FirstOrDefaultAsync(x => x.InstrumentId == id);
        if (i == null) return [];
        var maintenance = await context.MaintenanceHistories.AsNoTracking().Where(x => x.EquipmentId == i.EquipmentId).OrderByDescending(x => x.ExecutionDate).FirstOrDefaultAsync();
        var range = i.RangeMin.HasValue || i.RangeMax.HasValue ? $"{i.RangeMin} - {i.RangeMax}" : "";
        return [new(i.InstrumentId, i.Equipment?.TagNumber ?? "", i.InstrumentType, i.LoopNumber ?? "", i.System ?? "", i.SignalClass ?? "", i.ProcessVariable ?? "", range, i.Unit ?? "", i.SignalType ?? "", i.Accuracy ?? "",
            i.CurrentStatus, CalibrationStatus(i.NextCalibrationDue), i.CalibrationInterval, i.LastCalibrationDate, i.NextCalibrationDue, i.IsActive, maintenance?.ExecutionDate, maintenance?.ActionTaken ?? maintenance?.Description ?? "",
            i.EquipmentId, i.Equipment?.Name ?? "", i.Equipment?.Manufacturer ?? "", i.Equipment?.Model ?? "", i.Equipment?.Description ?? "", i.OutputSignal ?? "", i.PowerSupply ?? "", i.Communication ?? "", i.IPRating ?? "", i.ProcessConnection ?? "", i.ElectricalConnection ?? "", i.HazardousArea ?? "", i.ExProtection ?? "", i.Zone ?? "", i.GasGroup ?? "", i.TempClass ?? "", i.FailAction ?? "", i.SIL ?? "", i.JunctionBox ?? "", i.MarshallingCabinet ?? "", i.CableNumber ?? "", i.BarrierRelay ?? "", i.IOCardChannel ?? "", i.SystemCabinet ?? "",
            i.AlarmSetpoint.HasValue || i.TripSetpoint.HasValue ? $"{i.AlarmSetpoint} / {i.TripSetpoint}" : "")];
    }

    [PEMS.Application.Common.PemsOperation("Instrument", "Calibrations")]
    public async Task<List<InstrumentCalibrationRow>> CalibrationsAsync(int id)
        => await context.CalibrationHistories.AsNoTracking().Include(x => x.Technician).Where(x => x.InstrumentId == id).OrderByDescending(x => x.CalibrationDate)
            .Select(c => new InstrumentCalibrationRow(c.CalibrationHistoryId, c.CalibrationDate, c.CalibrationType, c.StandardReference ?? "", c.AsFound ?? "", c.AsLeft ?? "", c.Result,
                c.Technician != null ? c.Technician.FirstName + " " + c.Technician.LastName : "", c.CertificateNo ?? "", c.NextDue, c.Remarks ?? "")).ToListAsync();

    [PEMS.Application.Common.PemsOperation("Instrument", "CauseEffects")]
    public async Task<List<InstrumentCauseEffectRow>> CauseEffectsAsync(int id)
        => await context.CauseEffects.AsNoTracking().Include(x => x.Alarm).Where(x => x.Alarm!.InstrumentId == id && x.Alarm.IsActive && x.IsActive)
            .Select(c => new InstrumentCauseEffectRow(c.CauseEffectId, c.Alarm!.AlarmTag, c.Cause, c.Effect, c.ActionType ?? "", c.TripSignal ?? "")).ToListAsync();

    // ---- commands
    // append-only like CalibrationHistory: no update or delete of an earlier record; the due dates are cached on the instrument for the master list
    [PEMS.Application.Common.PemsOperation("Instrument", "AddCalibration")]
    public async Task<(bool Success, string? Error)> AddCalibrationAsync(int instrumentId, DateTime calibrationDate, string result, string? calibrationType = null, string? standardReference = null, string? asFound = null,
        string? asLeft = null, int? technicianEmployeeId = null, string? certificateNo = null, string? remarks = null)
    {
        var instrument = await context.Instruments.FirstOrDefaultAsync(x => x.InstrumentId == instrumentId);
        if (instrument == null) return (false, "Inst_Err_InstrumentNotFound");

        DateTime? nextDue = instrument.CalibrationInterval.HasValue ? calibrationDate.AddDays(instrument.CalibrationInterval.Value) : null;
        await context.CalibrationHistories.AddAsync(new CalibrationHistory
        {
            InstrumentId = instrumentId, CalibrationDate = calibrationDate, CalibrationType = string.IsNullOrWhiteSpace(calibrationType) ? "Routine" : calibrationType,
            StandardReference = standardReference, AsFound = asFound, AsLeft = asLeft, Result = string.IsNullOrWhiteSpace(result) ? "Pass" : result,
            TechnicianEmployeeId = technicianEmployeeId, CertificateNo = certificateNo, NextDue = nextDue, Remarks = remarks, CreatedDate = DateTime.Now
        });
        instrument.LastCalibrationDate = calibrationDate;
        instrument.NextCalibrationDue = nextDue;
        await context.SaveChangesAsync();
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("Instrument", "AddAlarm")]
    public async Task<(bool Success, string? Error)> AddAlarmAsync(int instrumentId, string alarmTag, string alarmType, string priority, decimal? setPoint = null, string? unit = null, string? description = null, string? action = null)
    {
        if (!await context.Instruments.AnyAsync(x => x.InstrumentId == instrumentId)) return (false, "Inst_Err_InstrumentNotFound");
        await context.Alarms.AddAsync(new Alarm
        {
            InstrumentId = instrumentId, AlarmTag = alarmTag, AlarmType = alarmType, Priority = priority, SetPoint = setPoint, Unit = unit, Description = description, Action = action, IsActive = true, CreatedDate = DateTime.Now
        });
        await context.SaveChangesAsync();
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("Instrument", "AddCauseEffect")]
    public async Task<(bool Success, string? Error)> AddCauseEffectAsync(int alarmId, string cause, string effect, string? actionType = null, string? tripSignal = null, string? description = null)
    {
        if (!await context.Alarms.AnyAsync(x => x.AlarmId == alarmId)) return (false, "Inst_Err_AlarmNotFound");
        await context.CauseEffects.AddAsync(new CauseEffect
        {
            AlarmId = alarmId, Cause = cause, Effect = effect, ActionType = actionType, TripSignal = tripSignal, Description = description, IsActive = true, CreatedDate = DateTime.Now
        });
        await context.SaveChangesAsync();
        return (true, null);
    }

    // one main control loop per instrument, like the one-to-one instrument and equipment
    [PEMS.Application.Common.PemsOperation("Instrument", "AssignControlLoop")]
    public async Task<(bool Success, string? Error)> AssignControlLoopAsync(int instrumentId, string loopNumber, string? description = null, string? processArea = null, string? controllerType = null, string? controllerSystem = null)
    {
        if (!await context.Instruments.AnyAsync(x => x.InstrumentId == instrumentId)) return (false, "Inst_Err_InstrumentNotFound");
        if (await context.ControlLoops.AnyAsync(x => x.InstrumentId == instrumentId && x.IsActive)) return (false, "Inst_Err_LoopAlreadyAssigned");
        await context.ControlLoops.AddAsync(new ControlLoop
        {
            LoopNumber = loopNumber, Description = description, ProcessArea = processArea, ControllerType = controllerType, ControllerSystem = controllerSystem, InstrumentId = instrumentId, IsActive = true, CreatedDate = DateTime.Now
        });
        await context.SaveChangesAsync();
        return (true, null);
    }

    // one human click, like Alert to WorkRequest in the inspection module: there is no live event source (SCADA/DCS feed) to raise a work request from
    [PEMS.Application.Common.PemsOperation("Instrument", "RaiseWorkRequest")]
    public async Task<(bool Success, string? Error)> RaiseWorkRequestAsync(int causeEffectId)
    {
        var causeEffect = await context.CauseEffects.Include(x => x.Alarm).ThenInclude(a => a!.Instrument).ThenInclude(i => i!.Equipment).FirstOrDefaultAsync(x => x.CauseEffectId == causeEffectId);
        if (causeEffect?.Alarm?.Instrument == null) return (false, "Inst_Err_CauseEffectNotFound");

        var employeeId = await EmployeeIdAsync();
        if (!employeeId.HasValue) return (false, "Inst_Err_NoEmployee");

        var instrument = causeEffect.Alarm.Instrument;
        var title = $"I&C Alarm/Trip - {causeEffect.Alarm.AlarmTag} - Equipment #{instrument.EquipmentId}";
        var reportedCondition = $"آلارم {causeEffect.Alarm.AlarmTag} ({causeEffect.Alarm.AlarmType}): علت «{causeEffect.Cause}» → نتیجه «{causeEffect.Effect}»" +
            (string.IsNullOrWhiteSpace(causeEffect.ActionType) ? "" : $" - اقدام: {causeEffect.ActionType}") +
            (string.IsNullOrWhiteSpace(causeEffect.TripSignal) ? "" : $" (سیگنال: {causeEffect.TripSignal})") + ".";
        var priority = causeEffect.Alarm.Priority is "Critical" or "High" ? causeEffect.Alarm.Priority : "High";

        // SCRUM-1250 (wave 3): the work request is made by the record engine on the model work.work-request
        var created = await records.CreateAsync("work.work-request", new Dictionary<string, object?>
        {
            ["title"] = title, ["description"] = reportedCondition, ["requested-by"] = employeeId.Value, ["equipment"] = instrument.EquipmentId, ["reported-condition"] = reportedCondition, ["requested-priority"] = priority,
        });
        return created.Id.HasValue ? (true, null) : (false, created.Refusal);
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
