using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Services;

namespace PEMS.Tests.Definitions;

public sealed class ProductionCreateDefinitionsTests
{
    private static readonly OperationCatalog Catalog = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly);
    private static readonly EntityCatalog Entities = EntityCatalog.Default();

    [Fact]
    public async Task Order_create_from_shipped_action_keeps_equipment_warehouse_material_and_catalog_product_separate()
    {
        using var host = NewHost();
        using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var product = new ProductionProduct { ProductionProductId = 42, Code = "CAT-42", Name = "Catalog product" };
        var material = new MaterialItem { MaterialItemId = 12, MaterialCode = "MAT-12", Description = "Warehouse material", IsActive = true };
        var center = new ProductionWorkCenter { Code = "WC-1", Name = "Line 1", IsActive = true };
        var equipment = new Equipment { TagNumber = "EQ-1", Name = "Mixer", IsActive = true };
        db.AddRange(product, material, center, equipment);
        await db.SaveChangesAsync();

        var fields = Payload("form", "production-order-create")["fields"]!.AsArray();
        Assert.Contains(fields, f => (string?)f!["name"] == "equipmentId" && (string?)f["optionsFrom"] == "production-equipment");
        Assert.Contains(fields, f => (string?)f!["name"] == "materialItemId" && (bool?)f["required"] == true);
        var result = await Submit(host, "production-order-create", ("materialItemId", Id(material.MaterialItemId)),
            ("productionWorkCenterId", Id(center.ProductionWorkCenterId)), ("plannedQuantity", "10"),
            ("equipmentId", Id(equipment.EquipmentId)), ("productionProductId", Id(product.ProductionProductId)));
        Assert.True(result);

        var saved = await db.ProductionOrders.AsNoTracking().SingleAsync();
        Assert.Equal(material.MaterialItemId, saved.MaterialItemId);
        Assert.Equal(equipment.EquipmentId, saved.EquipmentId);
        Assert.Equal(product.ProductionProductId, saved.ProductionProductId);
        var reopened = Assert.Single(await scope.ServiceProvider.GetRequiredService<IProductionOperations>().OrderHeadAsync(saved.ProductionOrderId));
        Assert.Equal("CAT-42 - Catalog product", reopened.CatalogProduct);
        Assert.Equal("EQ-1", reopened.Equipment);
        Assert.Contains("MAT-12", reopened.Material);
    }

    [Fact]
    public async Task Recipe_create_from_shipped_action_keeps_catalog_link_and_legacy_product_text()
    {
        using var host = NewHost();
        using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var product = new ProductionProduct { Code = "CAT-1", Name = "Catalog product" };
        db.ProductionProducts.Add(product);
        await db.SaveChangesAsync();

        var created = await CreateRecipe(host, ("code", " R-1 "), ("name", "Recipe"),
            ("baseOutputQuantity", "10"), ("productionProductId", Id(product.ProductionProductId)),
            ("productCode", "OLD-SKU"), ("productName", "Historical label"));
        Assert.True(created.Ok, created.FormError?.ToString());

        var saved = await db.ProductionRecipes.AsNoTracking().SingleAsync();
        Assert.Equal(product.ProductionProductId, saved.ProductionProductId);
        // Robust DEC B2 (SCRUM-1072): the defaults of the old operation (version 1, Hybrid, EA), the code trimmed, the recipe active
        Assert.Equal(("R-1", 1, "Hybrid", "EA", true), (saved.Code, saved.VersionNumber, saved.ManufacturingMode, saved.BaseOutputUnit, saved.IsActive));
        var reopened = Assert.Single(await Rows(host, "production-recipe-head", ("f.productionRecipeId", "eq:" + Id(saved.ProductionRecipeId))));
        Assert.Equal("CAT-1 - Catalog product", reopened["catalogProduct"]);
        Assert.Equal("OLD-SKU", reopened["productCode"]);
        Assert.Equal("Historical label", reopened["productName"]);
        Assert.Equal("Active", reopened["status"]);
    }

    [Fact]
    public async Task Recipe_create_refuses_a_repeated_code_and_version_and_a_base_quantity_not_above_zero_and_the_list_counts_items()
    {
        using var host = NewHost();
        using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();

        Assert.True((await CreateRecipe(host, ("code", "R-1"), ("name", "Recipe"), ("baseOutputQuantity", "10"), ("versionNumber", "0"))).Ok);
        Assert.False((await CreateRecipe(host, ("code", "R-1"), ("name", "Again"), ("baseOutputQuantity", "5"))).Ok);                  // R-1 version 1 again
        Assert.True((await CreateRecipe(host, ("code", "R-1"), ("name", "Version 2"), ("baseOutputQuantity", "5"), ("versionNumber", "2"), ("manufacturingMode", "Process"))).Ok);
        Assert.False((await CreateRecipe(host, ("code", "R-2"), ("name", "Zero"), ("baseOutputQuantity", "0"))).Ok);
        Assert.False((await CreateRecipe(host, ("code", "R-3"), ("name", "Negative"), ("baseOutputQuantity", "-1"))).Ok);

        var first = await db.ProductionRecipes.AsNoTracking().SingleAsync(r => r.VersionNumber == 1);
        db.ProductionRecipeItems.AddRange(new ProductionRecipeItem { ProductionRecipeId = first.ProductionRecipeId, SequenceNo = 10, MaterialCode = "M-1", MaterialName = "Item 1", ItemType = "Input", Unit = "KG" },
            new ProductionRecipeItem { ProductionRecipeId = first.ProductionRecipeId, SequenceNo = 20, MaterialCode = "M-2", MaterialName = "Item 2", ItemType = "Input", Unit = "KG" });
        await db.SaveChangesAsync();

        var list = await Rows(host, "production-recipes");
        Assert.Equal([2, 1], list.Select(r => Convert.ToInt32(r["versionNumber"], CultureInfo.InvariantCulture)).ToList());   // by code, the newest version first
        Assert.Equal([0L, 2L], list.Select(r => Convert.ToInt64(r["itemCount"], CultureInfo.InvariantCulture)).ToList());
        var process = Assert.Single(await Rows(host, "production-recipes", ("f.mode", "Process")));                           // the mode filter of the page
        Assert.Equal(2, Convert.ToInt32(process["versionNumber"], CultureInfo.InvariantCulture));
        Assert.Equal(2, (await Rows(host, "production-recipes", ("f.mode", ""))).Count);                                       // no mode: every recipe
        Assert.Single(await Rows(host, "production-recipes", ("q", "Version 2")));
    }

    [Fact]
    public async Task Shipped_options_only_list_active_catalog_products_and_commands_reject_inactive_product()
    {
        using var host = NewHost();
        using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var available = new ProductionProduct { Code = "ACTIVE", Name = "Available" };
        var inactive = new ProductionProduct { Code = "INACTIVE", Name = "Unavailable", IsActive = false };
        var material = new MaterialItem { MaterialCode = "MAT-12", Description = "Warehouse material", IsActive = true };
        var center = new ProductionWorkCenter { Code = "WC-1", Name = "Line 1", IsActive = true };
        db.AddRange(available, inactive, material, center);
        await db.SaveChangesAsync();

        var optionsDefinition = Payload("data-source", "production-product-choices");
        var provider = new EntityOptionsProvider(host.GetRequiredService<IServiceScopeFactory>(), EntityCatalog.Default());   // SCRUM-1064: the entity options with the label template
        Assert.Equal("provider", (string?)optionsDefinition["kind"]);
        Assert.Equal(provider.Key, (string?)optionsDefinition["provider"]);
        var parameters = optionsDefinition["parameters"]!.AsObject().ToDictionary(p => p.Key, p => (string?)p.Value);
        var option = Assert.Single(await provider.LoadAsync(new DataSourceRequest("en", [], "planner", parameters), CancellationToken.None));
        Assert.Equal(Id(available.ProductionProductId), option.Value);
        Assert.Equal("ACTIVE - Available", option.Label.Resolve(new CultureInfo("en")));
        Assert.False(await Submit(host, "production-order-create", ("materialItemId", Id(material.MaterialItemId)),
            ("productionWorkCenterId", Id(center.ProductionWorkCenterId)), ("plannedQuantity", "10"),
            ("productionProductId", Id(inactive.ProductionProductId))));
        Assert.False((await CreateRecipe(host, ("code", "R-1"), ("name", "Recipe"), ("baseOutputQuantity", "10"), ("productionProductId", Id(inactive.ProductionProductId)))).Ok);
        Assert.Empty(await db.ProductionOrders.ToListAsync());
        Assert.Empty(await db.ProductionRecipes.ToListAsync());
    }

    private static ServiceProvider NewHost()
    {
        var dbName = "production-create-" + Guid.NewGuid();
        return new ServiceCollection()
            .AddScoped(_ => PemsDbContextFactory.CreateInMemory(dbName))
            .AddSingleton<IDefinitionAccess, AllowDefinitions>()
            .AddSingleton<INumberingService, FixedNumbering>()
            .AddScoped<IProductionOrderService, ProductionOrderService>()
            .AddScoped<IProductionRecipeService, ProductionRecipeService>()
            .AddScoped<IProductionOperations>(services => new ProductionOperations(
                services.GetRequiredService<IProductionOrderService>(), null!,
                services.GetRequiredService<IProductionRecipeService>(),
                null!, services.GetRequiredService<PEMSDbContext>()))
            .AddSingleton(Catalog)   // SCRUM-1072: the validation operation of recipe create
            .BuildServiceProvider();
    }

    // Robust DEC B2 (SCRUM-1072): recipe create runs on entity.create, with ValidateCreate as its validation operation
    private static async Task<ActionOutcome> CreateRecipe(ServiceProvider host, params (string Name, string? Value)[] fields)
    {
        var action = Payload("action", "production-recipe-create");
        Assert.Equal("entity.create", (string?)action["handler"]);
        return await new EntityCreateAction(host.GetRequiredService<IServiceScopeFactory>(), Entities).ExecuteAsync(new ActionInvocation(fields.ToDictionary(x => x.Name, x => x.Value),
            "en", [], null, action["parameters"]!.AsObject()), CancellationToken.None);
    }

    // The rows of a shipped entity grid data source, as the page asks for them
    private static async Task<List<Dictionary<string, object?>>> Rows(ServiceProvider host, string key, params (string Name, string Value)[] query)
    {
        var source = Payload("data-source", key);
        Assert.Equal("entity", (string?)source["provider"]);
        var parameters = source["parameters"]!.AsObject().ToDictionary(p => p.Key, p => p.Value is JsonValue value && value.TryGetValue<string>(out var text) ? text : p.Value?.ToJsonString());
        var page = await new EntityGridProvider(host.GetRequiredService<IServiceScopeFactory>(), Entities).QueryAsync(
            new GridDataRequest(GridRequest.FromQuery(query.Select(q => new KeyValuePair<string, string?>(q.Name, q.Value))), "en", [], "planner", parameters), CancellationToken.None);
        return page.Items.Cast<Dictionary<string, object?>>().ToList();
    }

    private static async Task<bool> Submit(ServiceProvider host, string key, params (string Name, string? Value)[] fields)
    {
        var handler = new OperationInvokeAction(host.GetRequiredService<IServiceScopeFactory>(), Catalog);
        var action = Payload("action", key);
        Assert.Equal("field:productionProductId", (string?)action["parameters"]!["args"]!["productionProductId"]);
        return (await handler.ExecuteAsync(new ActionInvocation(fields.ToDictionary(x => x.Name, x => x.Value),
            "en", [], null, action["parameters"]!.AsObject()), CancellationToken.None)).Ok;
    }

    private static JsonObject Payload(string kind, string key)
    {
        for (var parent = new DirectoryInfo(AppContext.BaseDirectory); parent is not null; parent = parent.Parent)
        {
            var path = Path.Combine(parent.FullName, "PEMS.Persistence", "Definitions", "System", kind, "core", key + ".json");
            if (File.Exists(path)) return JsonNode.Parse(File.ReadAllText(path))!["payload"]!.AsObject();
        }
        throw new FileNotFoundException(key);
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private sealed class FixedNumbering : INumberingService
    {
        public Task<string> GetNextNumberAsync(string documentType, string? scopeKey = null) => Task.FromResult("ORD-1");
    }

    private sealed class AllowDefinitions : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }
}
