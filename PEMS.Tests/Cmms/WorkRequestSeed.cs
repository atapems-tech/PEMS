using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Tests.Cmms;

/// <summary>
/// SCRUM-1250 (wave 3): a work request is made by the record engine on the model work.work-request (WorkRequestModelShippedTests pins its rules), no longer by WorkRequestService, so the
/// service tests that need a request to move through the workflow add the row as the model's create would leave it: a Draft with its number, its derived priority and its source.
/// </summary>
internal static class WorkRequestSeed
{
    private static int _n;

    public static async Task<int> AddAsync(PEMSDbContext ctx, string title = "Pump vibration", int requestedBy = 1, int? equipmentId = 1, int? functionalLocationId = null, string priority = "Medium",
        Action<WorkRequest>? tweak = null)
    {
        var row = new WorkRequest
        {
            RequestNumber = $"WR-T{Interlocked.Increment(ref _n):D5}", Title = title, Description = "desc", ReportedCondition = "vibration", RequestedById = requestedBy, RequestedDate = DateTime.Now,
            EquipmentId = equipmentId, FunctionalLocationId = functionalLocationId, Priority = priority, RequestedPriority = priority, Status = "Draft", IsActive = true,
        };
        tweak?.Invoke(row);
        ctx.WorkRequests.Add(row);
        await ctx.SaveChangesAsync();
        return row.WorkRequestId;
    }
}
