using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1474: the grants stored for a model decide who reads and writes its rows.</summary>
public sealed class ModelGrantsTests
{
    private const string Model = """
        { "permissions": { "read": "Shop.View", "create": "Shop.Edit", "edit": "Shop.Edit", "delete": "Shop.Edit" }, "titleField": "name",
          "fields": [ { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    private sealed class Grants(params DefinitionGrantRecord[] rows) : IDefinitionGrantStore
    {
        public Task<IReadOnlyList<DefinitionGrantRecord>> ForAsync(string kind, string key, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DefinitionGrantRecord>>(rows.Where(r => r.Kind == kind && r.Key == key).ToList());
    }

    private static DefinitionGrantRecord Clerk(string effect) => new("model", "shop.order", "Clerk", effect);

    /// <summary>Whether a clerk may read and write the model.</summary>
    private static async Task<bool> OpensAsync(bool permission, params DefinitionGrantRecord[] rows)
    {
        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("model", "shop.order", "core", 1, Model, "h"))).AddSingleton<RecordModelRegistry>()
            .AddSingleton<IDefinitionAccess>(new PermissionDefinitionAccess(new FakePermissionService { AllowAll = permission }, new Grants(rows))).BuildServiceProvider();
        var type = await services.GetRequiredService<RecordModelRegistry>().GetAsync("shop.order", default);
        Assert.NotNull(type);
        var reads = await RecordAccess.CanReadAsync(services, type, ["Clerk"], default);
        Assert.Equal(reads, await RecordAccess.CanWriteAsync(services, type, "Shop.Edit", ["Clerk"], default));
        return reads;
    }

    [Fact]
    public async Task A_deny_closes_the_model_and_an_allow_opens_it()
    {
        Assert.True(await OpensAsync(permission: true));
        Assert.False(await OpensAsync(permission: true, Clerk("deny")));
        Assert.False(await OpensAsync(permission: false));
        Assert.True(await OpensAsync(permission: false, Clerk("allow")));
    }
}
