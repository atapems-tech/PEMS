using Microsoft.EntityFrameworkCore;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Production;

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
