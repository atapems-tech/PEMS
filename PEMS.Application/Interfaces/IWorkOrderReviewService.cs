using PEMS.Application.Common;

namespace PEMS.Application.Interfaces;

public interface IWorkOrderReviewService
{
    // ارجاع WorkOrder به چند دیسیپلین برای ثبت نظر - شروع گردش‌کار موازی
    [PemsOperation("WorkOrderReview", "Request", "WorkOrder.Edit")]
    Task RequestDisciplineReviewAsync(
        int workOrderId, IReadOnlyList<int> disciplineIds,
        int? actionByEmployeeId, string? ipAddress = null, string? userAgent = null);

    // ثبت نظر یک دیسیپلین خاص
    [PemsOperation("WorkOrderReview", "Respond", "WorkOrder.View")]
    Task RespondAsync(
        int workOrderId, string decision, string? findings, string? failureModeCode, string? failureCauseCode,
        int actorEmployeeId, int actorDisciplineId, string? ipAddress = null, string? userAgent = null);

    Task<IReadOnlyList<(int DisciplineId, string DisciplineName, string Status)>> GetDisciplineReviewStatusAsync(int workOrderId);

    // آیا بازبینی چند-دیسیپلینه فعالی روی این WorkOrder در جریانه (هنوز همه پاسخ ندادن)
    Task<bool> HasPendingDisciplineReviewAsync(int workOrderId);
}
