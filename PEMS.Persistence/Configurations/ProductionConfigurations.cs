using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class ProductionWorkCenterConfiguration() : Mapping<ProductionWorkCenter>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    builder.HasIndex(x => x.Code).IsUnique();

    builder.Restrict(x => x.FunctionalLocation, x => x.Equipment);
});

public sealed class ShiftDefinitionConfiguration() : Mapping<ShiftDefinition>(builder =>
{
    builder.Length(20, x => x.Code);
    builder.Length(100, x => x.Name);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class ProductionOrderConfiguration() : Mapping<ProductionOrder>(builder =>
{
    builder.Length(40, x => x.OrderNumber);
    builder.Length(20, x => x.Status);
    builder.Stored("decimal(18,3)", x => x.PlannedQuantity);

    // طبق بند ۲۵ سند فاز (Concurrency): جلوگیری از شماره‌ی سفارش تکراری در سطح دیتابیس،
    // نه فقط بررسی سمت اپلیکیشن.
    builder.HasIndex(x => x.OrderNumber).IsUnique();
    builder.HasIndex(x => x.Status);

    builder.Restrict(x => x.MaterialItem, x => x.Uom, x => x.ProductionWorkCenter, x => x.Equipment, x => x.ResponsibleEmployee);
});

public sealed class ProductionRunConfiguration() : Mapping<ProductionRun>(builder =>
{
    builder.Length(40, x => x.RunNumber);
    builder.Length(20, x => x.Status);

    builder.HasIndex(x => x.RunNumber).IsUnique();
    builder.HasIndex(x => x.Status);

    builder.RowOf(x => x.ProductionOrder, x => x.ProductionRuns);

    builder.Restrict(x => x.ProductionWorkCenter, x => x.Equipment, x => x.OperatorEmployee, x => x.ShiftDefinition);
});

public sealed class ProductionBatchConfiguration() : Mapping<ProductionBatch>(builder =>
{
    builder.Length(40, x => x.BatchNumber);
    builder.Length(20, x => x.QualityStatus);
    builder.Stored("decimal(18,3)", x => x.Quantity);

    builder.HasIndex(x => x.BatchNumber).IsUnique();
    builder.HasIndex(x => x.QualityStatus);

    builder.Restrict(x => x.ProductionOrder, x => x.ProductionRun, x => x.MaterialItem, x => x.Uom, x => x.QualityStatusChangedBy);
});

public sealed class ProductionInputConfiguration() : Mapping<ProductionInput>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.Quantity);

    builder.RowOf(x => x.ProductionRun, x => x.Inputs);

    builder.Restrict(x => x.MaterialItem, x => x.Uom);

    builder.RowOf(x => x.SourceProductionBatch, x => x.ConsumedAsSourceIn);

    builder.Restrict(x => x.InventoryTransaction, x => x.Employee);
});

public sealed class ProductionOutputConfiguration() : Mapping<ProductionOutput>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.Quantity);
    builder.Length(20, x => x.OutputClassification);

    builder.RowOf(x => x.ProductionRun, x => x.Outputs);

    builder.Restrict(x => x.MaterialItem);

    builder.RowOf(x => x.ProductionBatch, x => x.Outputs);

    builder.Restrict(x => x.Uom, x => x.InventoryTransaction, x => x.Employee);
});

public sealed class ProductionLossConfiguration() : Mapping<ProductionLoss>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.Quantity);
    builder.Length(30, x => x.LossCategory);

    builder.RowOf(x => x.ProductionRun, x => x.Losses);

    builder.Restrict(x => x.Uom, x => x.Employee);
});

public sealed class ProductionEventConfiguration() : Mapping<ProductionEvent>(builder =>
{
    builder.Length(40, x => x.EventType);

    builder.Restrict(x => x.ProductionOrder);

    builder.RowOf(x => x.ProductionRun, x => x.Events);

    builder.Restrict(x => x.Employee);
});
