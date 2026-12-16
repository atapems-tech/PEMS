using Microsoft.EntityFrameworkCore;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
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
    public async Task Create_and_list_recipes_and_reject_duplicate_code_version()
    {
        await using var db = NewDb();
        var svc = new ProductionRecipeService(db);

        var created = await svc.CreateAsync(new CreateProductionRecipeInput(
            "RCP-PE-01", "Polyethylene Grade A", "PRD-PE-A", "PE Resin A", 1, "Process", 1000m, "KG", "Standard batch"));
        Assert.True(created.ProductionRecipeId > 0);
        Assert.Equal("RCP-PE-01", created.Code);

        var list = await svc.ListAsync();
        Assert.Single(list);

        await Assert.ThrowsAsync<ConflictException>(() => svc.CreateAsync(new CreateProductionRecipeInput(
            "RCP-PE-01", "Duplicate", null, null, 1, "Process", 1000m, "KG", null)));
    }

    [Fact]
    public async Task CalculateRequirements_scales_net_and_gross_with_scrap_allowance()
    {
        await using var db = NewDb();
        var svc = new ProductionRecipeService(db);

        var recipe = await svc.CreateAsync(new CreateProductionRecipeInput(
            "RCP-HYB-01", "Hybrid Compound", "PRD-01", "Compound", 1, "Hybrid", 100m, "KG", null));

        await svc.AddItemAsync(new AddProductionRecipeItemInput(
            recipe.ProductionRecipeId, 10, "MAT-ETH", "Ethylene", "Input", 80m, "KG", 5m, true, null));
        await svc.AddItemAsync(new AddProductionRecipeItemInput(
            recipe.ProductionRecipeId, 20, "MAT-CAT", "Catalyst", "Input", 2m, "KG", 0m, true, null));

        var reqs = await svc.CalculateRequirementsAsync(recipe.ProductionRecipeId, 250m);
        Assert.Equal(2, reqs.Count);
        Assert.Equal(200m, reqs[0].NetPlannedQuantity);
        Assert.Equal(210m, reqs[0].GrossPlannedQuantity);
        Assert.Equal(5m, reqs[1].NetPlannedQuantity);
        Assert.Equal(5m, reqs[1].GrossPlannedQuantity);
    }
}
