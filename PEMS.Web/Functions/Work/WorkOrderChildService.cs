using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Work;

/// <summary>The child-row edits of a Work Order, moved out of WorkOrderController (SCRUM-437); see <see cref="IWorkOrderChildService"/>. Messages keep the wording the controller showed.</summary>
public sealed class WorkOrderChildService(PEMSDbContext context) : IWorkOrderChildService
{
    private static bool IsFa() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
    private static string L(string fa, string en) => IsFa() ? fa : en;

    public async Task<(bool Success, string? Error)> AddSpareUsageAsync(int workOrderId, int materialItemId, decimal quantity, decimal? unitCost, int? actorEmployeeId)
    {
        if (quantity <= 0) return (false, "تعداد مصرف باید بزرگ‌تر از صفر باشه.");
        if (unitCost.HasValue && unitCost.Value < 0) return (false, "قیمت واحد نمی‌تونه منفی باشه.");

        var materialItem = await context.MaterialItems.FirstOrDefaultAsync(x => x.MaterialItemId == materialItemId);
        if (materialItem == null) return (false, L("قلم کالا پیدا نشد یا غیرفعال است.", "The material item was not found or is inactive."));

        // طبق سند Inventory بخش ۹-۱۰: بدون انتخاب انبار در فرم فعلی، موجودترین انبار برای این متریال انتخاب می‌شه - Transaction است که رکورد واقعی رو نگه می‌داره، نه این انتخاب.
        // Phase 2 / P4: ترتیب قطعی (در تساوی کمترین MaterialStockId) و رد ردیف مبهم
        var stock = await context.MaterialStocks
            .Where(x => x.MaterialItemId == materialItemId && x.IsActive)
            .OrderByDescending(x => x.OnHandQuantity - x.ReservedQuantity)
            .ThenBy(x => x.MaterialStockId)
            .FirstOrDefaultAsync();

        if (stock != null)
        {
            var exact = await StockRowResolver.FindExactAsync(context, materialItemId, stock.WarehouseId, stock.StorageLocationId, activeOnly: true);
            if (exact.IsAmbiguous) return (false, StockRowResolver.AmbiguousMessage(materialItemId, stock.WarehouseId, stock.StorageLocationId, exact.CandidateIds));
        }

        if (stock == null || stock.AvailableQuantity < quantity)
            return (false, $"موجودی کافی نیست - موجودی قابل‌مصرف «{materialItem.Description}»: {stock?.AvailableQuantity ?? 0}.");

        await context.MaintenanceSpareUsages.AddAsync(new MaintenanceSpareUsage
        {
            WorkOrderId = workOrderId, MaterialItemId = materialItemId, Quantity = quantity, UnitCost = unitCost,
            TotalCost = unitCost.HasValue ? unitCost.Value * quantity : null, UsageDate = DateTime.Now,
            IsActive = true, CreatedDate = DateTime.Now
        });
        await context.InventoryTransactions.AddAsync(new InventoryTransaction
        {
            MaterialItemId = materialItemId, WarehouseId = stock.WarehouseId, StorageLocationId = stock.StorageLocationId,
            TransactionType = "Issue", Quantity = quantity, ReferenceType = "WorkOrder", ReferenceId = workOrderId,
            WorkOrderId = workOrderId, EmployeeId = actorEmployeeId, TransactionDate = DateTime.Now,
            Reason = $"مصرف در WorkOrder #{workOrderId}"
        });
        stock.OnHandQuantity -= quantity;
        stock.LastUpdated = DateTime.Now;

        try
        {
            // یک SaveChanges (یک تراکنش): مصرف + تراکنش Issue + کسر موجودی با هم ذخیره می‌شوند یا هیچ‌کدام
            await context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            return (false, "موجودی هم‌زمان توسط عملیات دیگری تغییر کرد و مصرف ثبت نشد؛ هیچ تغییری ذخیره نشد. دوباره تلاش کنید.");
        }

        return (true, stock.IsLowStock ? "مصرف قطعه ثبت شد - هشدار: موجودی این متریال کمه." : null);
    }

    public async Task<(bool Success, string? Error)> ReturnSpareUsageAsync(int maintenanceSpareUsageId, int workOrderId, decimal returnQuantity, string? reason, int? actorEmployeeId)
    {
        if (returnQuantity <= 0) return (false, "مقدار برگشتی باید بزرگ‌تر از صفر باشه.");
        // Phase 2 / P4: مقصد برگشت از تراکنش Issue همان مصرف (انبار/محل مبدأ) خوانده می‌شود؛ Usage و موجودی و تراکنش در یک SaveChanges
        var (success, error, notFound) = await WorkOrderSpareReturn.ReturnAsync(context, maintenanceSpareUsageId, workOrderId, returnQuantity, reason, actorEmployeeId);
        if (notFound) return (false, L("مصرف قطعه پیدا نشد.", "The spare usage was not found."));
        return (success, error);
    }
}
