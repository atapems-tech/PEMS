using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using Xunit;
using PEMS.Web.Functions.Production;

namespace PEMS.Tests.Cmms;

public sealed class ProductionRecipeServiceTests
{
    private static PEMSDbContext NewDb() => new(
        new DbContextOptionsBuilder<PEMSDbContext>()
            .UseInMemoryDatabase("ppc-recipe-" + Guid.NewGuid())
            .Options);

    [Fact]
    public async Task CalculateRequirements_scales_net_and_gross_with_scrap_allowance()
    {
        await using var db = NewDb();
        var svc = new ProductionRecipeService(db);

        var recipe = new ProductionRecipe { Code = "RCP-HYB-01", Name = "Hybrid Compound", ProductCode = "PRD-01", ProductName = "Compound", VersionNumber = 1, ManufacturingMode = "Hybrid", BaseOutputQuantity = 100m, BaseOutputUnit = "KG", IsActive = true };
        db.ProductionRecipes.Add(recipe);
        await db.SaveChangesAsync();
        db.ProductionRecipeItems.AddRange(
            new ProductionRecipeItem { ProductionRecipeId = recipe.ProductionRecipeId, SequenceNo = 10, MaterialCode = "MAT-ETH", MaterialName = "Ethylene", ItemType = "Input", StandardQuantityPerBase = 80m, Unit = "KG", ScrapAllowancePercent = 5m, IsCritical = true },
            new ProductionRecipeItem { ProductionRecipeId = recipe.ProductionRecipeId, SequenceNo = 20, MaterialCode = "MAT-CAT", MaterialName = "Catalyst", ItemType = "Input", StandardQuantityPerBase = 2m, Unit = "KG", ScrapAllowancePercent = 0m, IsCritical = true });
        await db.SaveChangesAsync();

        var reqs = await svc.CalculateRequirementsAsync(recipe.ProductionRecipeId, 250m);
        Assert.Equal(2, reqs.Count);
        Assert.Equal(200m, reqs[0].NetPlannedQuantity);
        Assert.Equal(210m, reqs[0].GrossPlannedQuantity);
        Assert.Equal(5m, reqs[1].NetPlannedQuantity);
        Assert.Equal(5m, reqs[1].GrossPlannedQuantity);
    }
}
