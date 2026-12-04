using PEMS.Application.Interfaces;

namespace PEMS.Web.Services;

/// <summary>SCRUM-749: the read side of ShiftHandoverController over IShiftHandoverService (the employee choices are the entity-options source shift-handover-employees, SCRUM-1109).</summary>
public sealed class ShiftHandoverOperations(IShiftHandoverService service) : IShiftHandoverOperations
{
    public async Task<List<ShiftHandoverRow>> ListAsync(string? status = null)
        => (await service.GetAllAsync(string.IsNullOrWhiteSpace(status) ? null : status)).Select(h => new ShiftHandoverRow(h.ShiftHandoverId, h.OutgoingName ?? "", h.IncomingName ?? "", h.ShiftLabel ?? "", h.HandoverDate, h.Status, h.PreparedDate, h.AcknowledgedDate, h.CompletedDate, h.ItemCount)).ToList();

    public async Task<List<ShiftHandoverHeadRow>> HeadAsync(int id)
        => await service.GetDetailsAsync(id) is { } h ? [new ShiftHandoverHeadRow(h.ShiftHandoverId, h.OutgoingName ?? "", h.IncomingName ?? "", h.ShiftLabel ?? "", h.HandoverDate, h.Status, h.Notes ?? "", h.PreparedDate, h.AcknowledgedDate, h.CompletedDate)] : [];

    public async Task<List<ShiftHandoverHistoryRow>> HistoryAsync(int id) => (await service.GetDetailsAsync(id))?.StatusHistory.Select(s => new ShiftHandoverHistoryRow(s.FromStatus, s.ToStatus, s.ChangedByName ?? "", s.ChangedDate, s.Reason ?? "")).ToList() ?? [];
}
