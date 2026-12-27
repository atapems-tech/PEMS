using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1474: a deny stored for the record type a model was converted from still closes the model; an allow stored there opens nothing.</summary>
public sealed class ConvertedGrantsTests
{
    private const string Model = """
        { "legacy": { "recordType": "shop-order", "columns": {} }, "permissions": { "read": "Shop.View", "create": "Shop.Edit", "edit": "Shop.Edit" }, "titleField": "name",
          "fields": [ { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
                      { "slug": "state", "type": "text", "maxLength": 20, "formerOptions": "order-states", "title": { "fa": "وضعیت", "en": "State" },
                        "choices": [ { "value": "new", "title": { "fa": "جدید", "en": "New" } } ] } ] }
        """;

    private sealed class Store : IDefinitionStore
    {
        private readonly PublishedDefinition _model = new("model", "shop.order", "core", 1, Model, "h");
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(kind == "model" && key == _model.Key ? _model : null);
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(kind == "model" ? [_model] : []);
    }

    private sealed class Grants(params DefinitionGrantRecord[] rows) : IDefinitionGrantStore
    {
        public Task<IReadOnlyList<DefinitionGrantRecord>> ForAsync(string kind, string key, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DefinitionGrantRecord>>(rows.Where(r => r.Kind == kind && r.Key == key).ToList());
    }

    private static DefinitionGrantRecord Old(string effect) => new("record-type", "shop-order", "Clerk", effect);
    private static DefinitionGrantRecord New(string effect) => new("model", "shop.order", "Clerk", effect);

    /// <summary>Whether a clerk may read and write the model, asked by its own key and by its old one.</summary>
    private static async Task<bool> OpensAsync(bool permission, params DefinitionGrantRecord[] rows)
    {
        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new Store()).AddSingleton<RecordTypeRegistry>()
            .AddSingleton<IDefinitionAccess>(new PermissionDefinitionAccess(new FakePermissionService { AllowAll = permission }, new Grants(rows))).BuildServiceProvider();
        var answers = new HashSet<bool>();
        foreach (var key in new[] { "shop.order", "shop-order" })
        {
            var type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, default);
            Assert.NotNull(type);
            answers.Add(await RecordAccess.CanReadAsync(services, type, ["Clerk"], default));
            answers.Add(await RecordAccess.CanWriteAsync(services, type, "Shop.Edit", ["Clerk"], default));
        }
        return Assert.Single(answers);
    }

    [Fact]
    public async Task A_deny_on_the_old_record_type_still_closes_the_model()
    {
        Assert.True(await OpensAsync(permission: true));
        Assert.False(await OpensAsync(permission: true, Old("deny")));
        Assert.False(await OpensAsync(permission: true, Old("deny"), New("allow")));   // a deny wins over a newer allow
        Assert.False(await OpensAsync(permission: true, Old("allow"), New("deny")));
    }

    [Fact]
    public async Task An_allow_on_the_old_record_type_opens_nothing()
    {
        Assert.False(await OpensAsync(permission: false, Old("allow")));
        Assert.True(await OpensAsync(permission: false, New("allow")));
        Assert.False(await OpensAsync(permission: false, New("allow"), Old("deny")));
    }

    [Theory]
    [InlineData("shop.order.options", "shop-order-options")]
    [InlineData("shop.order.state.options", "order-states")]
    [InlineData("shop.order.name.options", null)]
    [InlineData("shop.other.options", null)]
    [InlineData("order-states", null)]
    public async Task The_options_of_a_model_know_the_choice_list_they_replaced(string key, string? before)
        => Assert.Equal(before, await ConvertedKeys.OptionsBeforeAsync(new Store(), key));
}
