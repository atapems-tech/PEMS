using Microsoft.EntityFrameworkCore;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

public sealed class ProductionRecipeService(PEMSDbContext context) : IProductionRecipeService
{
    public async Task<List<ProductionRecipeDto>> ListAsync(CancellationToken ct = default)
        => await context.ProductionRecipes
            .AsNoTracking()
            .OrderBy(r => r.Code).ThenByDescending(r => r.VersionNumber)
            .Select(r => new ProductionRecipeDto(
                r.ProductionRecipeId, r.Code, r.Name, r.ProductCode, r.ProductName,
                r.VersionNumber, r.ManufacturingMode, r.BaseOutputQuantity, r.BaseOutputUnit,
                r.IsActive, r.Notes, r.Items.Count, r.ProductionProductId,
                r.ProductionProduct != null ? r.ProductionProduct.Code + " - " + r.ProductionProduct.Name : null))
            .ToListAsync(ct);

    public async Task<ProductionRecipeDto?> GetByIdAsync(int id, CancellationToken ct = default)
        => await context.ProductionRecipes
            .AsNoTracking()
            .Where(r => r.ProductionRecipeId == id)
            .Select(r => new ProductionRecipeDto(
                r.ProductionRecipeId, r.Code, r.Name, r.ProductCode, r.ProductName,
                r.VersionNumber, r.ManufacturingMode, r.BaseOutputQuantity, r.BaseOutputUnit,
                r.IsActive, r.Notes, r.Items.Count, r.ProductionProductId,
                r.ProductionProduct != null ? r.ProductionProduct.Code + " - " + r.ProductionProduct.Name : null))
            .FirstOrDefaultAsync(ct);

    public async Task<List<ProductionRecipeItemDto>> GetItemsAsync(int recipeId, CancellationToken ct = default)
        => await context.ProductionRecipeItems
            .AsNoTracking()
            .Where(i => i.ProductionRecipeId == recipeId)
            .OrderBy(i => i.SequenceNo).ThenBy(i => i.ProductionRecipeItemId)
            .Select(i => new ProductionRecipeItemDto(
                i.ProductionRecipeItemId, i.ProductionRecipeId, i.SequenceNo,
                i.MaterialCode, i.MaterialName, i.ItemType, i.StandardQuantityPerBase,
                i.Unit, i.ScrapAllowancePercent, i.IsCritical, i.Notes))
            .ToListAsync(ct);

    public async Task<ProductionRecipeDto> CreateAsync(CreateProductionRecipeInput input, CancellationToken ct = default)
    {
        var code = (input.Code ?? "").Trim();
        var name = (input.Name ?? "").Trim();
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name))
            throw new ArgumentException("Recipe code and name are required.");
        if (input.BaseOutputQuantity <= 0)
            throw new ArgumentException("Base output quantity must be greater than zero.");

        var version = input.VersionNumber <= 0 ? 1 : input.VersionNumber;
        var exists = await context.ProductionRecipes.AnyAsync(r => r.Code == code && r.VersionNumber == version, ct);
        if (exists)
            throw new ConflictException("production_recipe_duplicate", $"Production recipe '{code}' version {version} already exists.");

        ProductionProduct? product = null;
        if (input.ProductionProductId is int productId)
        {
            product = await context.ProductionProducts.AsNoTracking()
                .SingleOrDefaultAsync(p => p.ProductionProductId == productId && p.IsActive, ct);
            if (product is null)
                throw new PemsValidationException("The selected production product is not active or valid.",
                    [("productionProductId", "invalid")]);
        }

        var entity = new ProductionRecipe
        {
            Code = code,
            Name = name,
            ProductionProductId = input.ProductionProductId,
            ProductCode = input.ProductCode?.Trim(),
            ProductName = input.ProductName?.Trim(),
            VersionNumber = version,
            ManufacturingMode = string.IsNullOrWhiteSpace(input.ManufacturingMode) ? "Hybrid" : input.ManufacturingMode.Trim(),
            BaseOutputQuantity = input.BaseOutputQuantity,
            BaseOutputUnit = string.IsNullOrWhiteSpace(input.BaseOutputUnit) ? "EA" : input.BaseOutputUnit.Trim(),
            IsActive = true,
            Notes = input.Notes?.Trim()
        };
        context.ProductionRecipes.Add(entity);
        await context.SaveChangesAsync(ct);
        return new ProductionRecipeDto(
            entity.ProductionRecipeId, entity.Code, entity.Name, entity.ProductCode, entity.ProductName,
            entity.VersionNumber, entity.ManufacturingMode, entity.BaseOutputQuantity, entity.BaseOutputUnit,
            entity.IsActive, entity.Notes, 0, entity.ProductionProductId,
            product is null ? null : product.Code + " - " + product.Name);
    }

    public async Task<ProductionRecipeItemDto> AddItemAsync(AddProductionRecipeItemInput input, CancellationToken ct = default)
    {
        if (input.StandardQuantityPerBase <= 0)
            throw new ArgumentException("Standard quantity per base must be greater than zero.");
        if (input.ScrapAllowancePercent < 0 || input.ScrapAllowancePercent > 100)
            throw new ArgumentException("Scrap allowance percent must be between 0 and 100.");

        var recipeExists = await context.ProductionRecipes.AnyAsync(r => r.ProductionRecipeId == input.ProductionRecipeId, ct);
        if (!recipeExists)
            throw new NotFoundException($"Production recipe {input.ProductionRecipeId} was not found.");

        var item = new ProductionRecipeItem
        {
            ProductionRecipeId = input.ProductionRecipeId,
            SequenceNo = input.SequenceNo <= 0 ? 10 : input.SequenceNo,
            MaterialCode = (input.MaterialCode ?? "").Trim(),
            MaterialName = (input.MaterialName ?? "").Trim(),
            ItemType = string.IsNullOrWhiteSpace(input.ItemType) ? "Input" : input.ItemType.Trim(),
            StandardQuantityPerBase = input.StandardQuantityPerBase,
            Unit = string.IsNullOrWhiteSpace(input.Unit) ? "KG" : input.Unit.Trim(),
            ScrapAllowancePercent = input.ScrapAllowancePercent,
            IsCritical = input.IsCritical,
            Notes = input.Notes?.Trim()
        };
        context.ProductionRecipeItems.Add(item);
        await context.SaveChangesAsync(ct);
        return new ProductionRecipeItemDto(
            item.ProductionRecipeItemId, item.ProductionRecipeId, item.SequenceNo,
            item.MaterialCode, item.MaterialName, item.ItemType, item.StandardQuantityPerBase,
            item.Unit, item.ScrapAllowancePercent, item.IsCritical, item.Notes);
    }

    public async Task<List<ProductionRequirementRowDto>> CalculateRequirementsAsync(int recipeId, decimal targetOutputQuantity, CancellationToken ct = default)
    {
        if (targetOutputQuantity <= 0)
            throw new ArgumentException("Target output quantity must be greater than zero.");

        var recipe = await context.ProductionRecipes
            .AsNoTracking()
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.ProductionRecipeId == recipeId, ct);
        if (recipe is null)
            throw new NotFoundException($"Production recipe {recipeId} was not found.");

        var scale = targetOutputQuantity / recipe.BaseOutputQuantity;
        return recipe.Items
            .OrderBy(i => i.SequenceNo).ThenBy(i => i.ProductionRecipeItemId)
            .Select(i =>
            {
                var net = Math.Round(i.StandardQuantityPerBase * scale, 4, MidpointRounding.AwayFromZero);
                var gross = Math.Round(net * (1m + (i.ScrapAllowancePercent / 100m)), 4, MidpointRounding.AwayFromZero);
                return new ProductionRequirementRowDto(i.MaterialCode, i.MaterialName, i.ItemType, i.Unit, net, gross, i.IsCritical);
            })
            .ToList();
    }
}
