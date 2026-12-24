using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Workspace;

namespace PEMS.Tests.Cmms;

/// <summary>
/// طبق «PEMS Operations Phase 2A — Foundational Hardening» بخش ۲۱-۲۲: فقط معیارهای قطعی -
/// Gross/Net عمداً غایب است (اثبات ساختاری). همیشه از ProductionOutput/ProductionLoss/
/// ProductionBatch/ProductionTarget می‌خواند - هرگز یک ذخیره‌ی دوم.
/// </summary>
public class OperationsReportServiceTests
{
    private static PEMS.Persistence.Context.PEMSDbContext CreateContext(string dbName) =>
        PemsDbContextFactory.CreateInMemory($"OperationsReport_{dbName}");

    /// <summary>The rows the production definitions write (SCRUM-1250: the order and run services are gone; the report reads the tables).</summary>
    private sealed class Rows(PEMS.Persistence.Context.PEMSDbContext ctx, int orderId)
    {
        private int _batches;

        public async Task<(bool Success, string? Error, int? ProductionBatchId)> RecordOutputAsync(int runId, int materialItemId, int? batchId, decimal quantity, int? uomId, string classification, string? notes, int? employeeId)
        {
            var batch = new ProductionBatch { BatchNumber = $"PB-{++_batches:0000}", ProductionOrderId = orderId, ProductionRunId = runId, MaterialItemId = materialItemId, Quantity = quantity, ProducedDate = DateTime.Now, QualityStatus = "Produced", CreatedDate = DateTime.Now };
            ctx.ProductionBatches.Add(batch);
            await ctx.SaveChangesAsync();
            ctx.ProductionOutputs.Add(new ProductionOutput { ProductionRunId = runId, MaterialItemId = materialItemId, ProductionBatchId = batch.ProductionBatchId, Quantity = quantity, UomId = uomId, OutputClassification = classification, TransactionDate = DateTime.Now });
            await ctx.SaveChangesAsync();
            return (true, null, batch.ProductionBatchId);
        }

        private async Task Quality(int batchId, string status)
        {
            (await ctx.ProductionBatches.FindAsync(batchId))!.QualityStatus = status;
            await ctx.SaveChangesAsync();
        }

        public Task SubmitBatchForQcAsync(int batchId, int? employeeId) => Quality(batchId, "AwaitingQC");
        public Task ReleaseBatchAsync(int batchId, int? employeeId) => Quality(batchId, "Released");
        public Task RejectBatchAsync(int batchId, string reason, int? employeeId) => Quality(batchId, "Rejected");

        public async Task RecordLossAsync(int runId, decimal quantity, int? uomId, string category, string? notes, int? employeeId)
        {
            ctx.ProductionLosses.Add(new ProductionLoss { ProductionRunId = runId, Quantity = quantity, UomId = uomId, LossCategory = category, TransactionDate = DateTime.Now });
            await ctx.SaveChangesAsync();
        }
    }

    private static async Task<(MaterialItem material, ProductionWorkCenter wc, Rows runService, int orderId, int runId)> SeedRunningRunAsync(PEMS.Persistence.Context.PEMSDbContext ctx)
    {
        var fl = new FunctionalLocation { Code = "FL-1", Name = "Area 100", IsActive = true };
        ctx.FunctionalLocations.Add(fl);
        var material = new MaterialItem { MaterialCode = "MAT-1", Description = "Test Material", IsActive = true };
        ctx.MaterialItems.Add(material);
        await ctx.SaveChangesAsync();

        var wc = new ProductionWorkCenter { Code = "WC-1", Name = "Line 1", FunctionalLocationId = fl.FunctionalLocationId, IsActive = true };
        ctx.ProductionWorkCenters.Add(wc);
        await ctx.SaveChangesAsync();

        var order = new ProductionOrder { OrderNumber = "PRO-0001", MaterialItemId = material.MaterialItemId, PlannedQuantity = 1000m, ProductionWorkCenterId = wc.ProductionWorkCenterId, Status = "InProgress", IsActive = true, CreatedDate = DateTime.Now, ActualStartDate = DateTime.Now };
        ctx.ProductionOrders.Add(order);
        await ctx.SaveChangesAsync();
        var run = new ProductionRun { ProductionOrderId = order.ProductionOrderId, RunNumber = "PRN-0001", Status = "InProgress", ProductionWorkCenterId = wc.ProductionWorkCenterId, StartDate = DateTime.Now, CreatedDate = DateTime.Now };
        ctx.ProductionRuns.Add(run);
        await ctx.SaveChangesAsync();

        return (material, wc, new Rows(ctx, order.ProductionOrderId), order.ProductionOrderId, run.ProductionRunId);
    }

    [Fact]
    public async Task GetSummaryAsync_TotalOutput_SumsAllOutputsInPeriod()
    {
        var ctx = CreateContext(nameof(GetSummaryAsync_TotalOutput_SumsAllOutputsInPeriod));
        var (material, wc, runService, _, runId) = await SeedRunningRunAsync(ctx);
        await runService.RecordOutputAsync(runId, material.MaterialItemId, null, 30m, null, "Primary", null, null);
        await runService.RecordOutputAsync(runId, material.MaterialItemId, null, 20m, null, "Primary", null, null);

        var reportService = new OperationsReportService(ctx);
        var summary = await reportService.GetSummaryAsync(PeriodType.Day, DateTime.Today, null, null, wc.ProductionWorkCenterId);

        Assert.Equal(50m, summary.TotalOutputQuantity);
    }

    [Fact]
    public async Task GetSummaryAsync_BreaksDownByQualityStatus_AcceptedRejectedPendingBlocked()
    {
        var ctx = CreateContext(nameof(GetSummaryAsync_BreaksDownByQualityStatus_AcceptedRejectedPendingBlocked));
        var (material, wc, runService, _, runId) = await SeedRunningRunAsync(ctx);

        var (_, _, b1) = await runService.RecordOutputAsync(runId, material.MaterialItemId, null, 10m, null, "Primary", null, null);
        var (_, _, b2) = await runService.RecordOutputAsync(runId, material.MaterialItemId, null, 20m, null, "Primary", null, null);
        var (_, _, b3) = await runService.RecordOutputAsync(runId, material.MaterialItemId, null, 15m, null, "Primary", null, null);

        await runService.SubmitBatchForQcAsync(b1!.Value, null);
        await runService.ReleaseBatchAsync(b1.Value, null);

        await runService.SubmitBatchForQcAsync(b2!.Value, null);
        await runService.RejectBatchAsync(b2.Value, "دلیل تست", null);

        // b3 هنوز در Produced می‌ماند - جزو PendingQc

        var reportService = new OperationsReportService(ctx);
        var summary = await reportService.GetSummaryAsync(PeriodType.Day, DateTime.Today, null, null, wc.ProductionWorkCenterId);

        Assert.Equal(10m, summary.AcceptedQuantity);
        Assert.Equal(20m, summary.RejectedQuantity);
        Assert.Equal(15m, summary.PendingQcQuantity);
        Assert.Equal(45m, summary.TotalOutputQuantity);
    }

    [Fact]
    public async Task GetSummaryAsync_IncludesLoss_FromProductionLoss()
    {
        var ctx = CreateContext(nameof(GetSummaryAsync_IncludesLoss_FromProductionLoss));
        var (_, wc, runService, _, runId) = await SeedRunningRunAsync(ctx);
        await runService.RecordLossAsync(runId, 5m, null, "ProcessLoss", null, null);

        var reportService = new OperationsReportService(ctx);
        var summary = await reportService.GetSummaryAsync(PeriodType.Day, DateTime.Today, null, null, wc.ProductionWorkCenterId);

        Assert.Equal(5m, summary.TotalLossQuantity);
    }

    [Fact]
    public async Task GetSummaryAsync_NoTarget_VarianceIsNull_NotZero()
    {
        var ctx = CreateContext(nameof(GetSummaryAsync_NoTarget_VarianceIsNull_NotZero));
        var (material, wc, runService, _, runId) = await SeedRunningRunAsync(ctx);
        await runService.RecordOutputAsync(runId, material.MaterialItemId, null, 10m, null, "Primary", null, null);

        var reportService = new OperationsReportService(ctx);
        var summary = await reportService.GetSummaryAsync(PeriodType.Day, DateTime.Today, null, null, wc.ProductionWorkCenterId);

        // طبق بند ۴ سند فاز: بدون هدف ثبت‌شده، Variance هرگز صفر نشان داده نمی‌شود (گمراه‌کننده می‌بود)
        Assert.Equal(0m, summary.TotalTargetQuantity);
        Assert.Null(summary.VarianceQuantity);
    }

    [Fact]
    public async Task GetSummaryAsync_WithTarget_ComputesVariance_FromProductionTarget()
    {
        var ctx = CreateContext(nameof(GetSummaryAsync_WithTarget_ComputesVariance_FromProductionTarget));
        var (material, wc, runService, _, runId) = await SeedRunningRunAsync(ctx);
        await runService.RecordOutputAsync(runId, material.MaterialItemId, null, 80m, null, "Primary", null, null);

        ctx.ProductionTargets.Add(new ProductionTarget { TargetDate = DateTime.Today, MaterialItemId = material.MaterialItemId, ProductionWorkCenterId = wc.ProductionWorkCenterId, TargetQuantity = 100m, IsActive = true });
        await ctx.SaveChangesAsync();

        var reportService = new OperationsReportService(ctx);
        var summary = await reportService.GetSummaryAsync(PeriodType.Day, DateTime.Today, null, null, wc.ProductionWorkCenterId);

        Assert.Equal(100m, summary.TotalTargetQuantity);
        Assert.Equal(-20m, summary.VarianceQuantity);
    }

    [Fact]
    public async Task GetSummaryAsync_OutputOutsidePeriod_IsExcluded()
    {
        var ctx = CreateContext(nameof(GetSummaryAsync_OutputOutsidePeriod_IsExcluded));
        var (material, wc, runService, _, runId) = await SeedRunningRunAsync(ctx);
        await runService.RecordOutputAsync(runId, material.MaterialItemId, null, 999m, null, "Primary", null, null);

        var reportService = new OperationsReportService(ctx);
        // فردا را می‌پرسیم - نباید خروجی امروز را ببیند
        var summary = await reportService.GetSummaryAsync(PeriodType.Day, DateTime.Today.AddDays(1), null, null, wc.ProductionWorkCenterId);

        Assert.Equal(0m, summary.TotalOutputQuantity);
    }

    [Fact]
    public void OperationsReportSummaryDto_HasNoGrossOrNetField()
    {
        // طبق بند ۴ سند فاز («Business Semantics Gate»): اثبات ساختاری - هیچ فیلد Gross/Net
        // در این DTO وجود ندارد، چون تعریف کسب‌وکاری آن هنوز حل‌نشده است.
        var properties = typeof(OperationsReportSummaryDto).GetProperties().Select(p => p.Name).ToList();

        Assert.DoesNotContain("GrossQuantity", properties);
        Assert.DoesNotContain("NetQuantity", properties);
    }
}
