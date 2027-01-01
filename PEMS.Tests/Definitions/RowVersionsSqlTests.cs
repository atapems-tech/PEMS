using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>Heavy: of two changes of one row that start from the same version, one is written, whether its table has a row version or not. A throwaway SQL
/// Server database; synthetic slugs only.</summary>
public sealed class RowVersionsSqlTests
{
    private const string Item = """{ "fields": [ { "slug": "key", "type": "text", "title": { "fa": "کلید", "en": "Key" } }, { "slug": "target", "type": "decimal", "title": { "fa": "هدف", "en": "Target" } } ] }""";

    // the adoption maps no row version, so the version is the hash of the row
    private const string Adopted = """
        { "adopt": { "entity": "KpiTarget", "table": { "name": "KpiTargets", "key": "KpiTargetId" }, "columns": { "key": "KpiKey", "target": "TargetValue" },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": "ModifiedDate", "updated-by": "ModifiedBy" }, "write": true },
          "fields": [ { "slug": "key", "type": "text", "maxLength": 60, "required": true, "title": { "fa": "کلید", "en": "Key" } },
                      { "slug": "target", "type": "decimal", "precision": 18, "scale": 4, "required": true, "title": { "fa": "هدف", "en": "Target" } } ] }
        """;

    private static readonly string[] Roles = ["Tester"];

    [Fact]
    public async Task Of_two_changes_from_one_version_one_is_written()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var h = await ModelSqlHarness.StartAsync(() => sql.NewContext(), ("item", Item));
        h.Adopted("target", Adopted);
        var versions = new RowVersions(h.Scopes, new EfActionTransaction(h.Scopes));
        foreach (var model in new[] { "item", "target" })
        {
            var id = await h.AddAsync(model, ("key", "a"), ("target", "1"));
            Task<byte[]?> VersionAsync() => versions.OfAsync(h.Key(model), int.Parse(id, CultureInfo.InvariantCulture), Roles, "tester", default);
            var read = await VersionAsync();
            Assert.NotNull(read);
            Assert.Equal(read, await VersionAsync());   // a read changes nothing

            Task<string> ChangeAsync(string target) => versions.HoldAsync<string>(h.Key(model), int.Parse(id, CultureInfo.InvariantCulture), Roles, "tester",
                held => held is not null && held.SequenceEqual(read!) ? null : "stale",
                async () => (await h.UpdateAsync(model, new JsonObject { ["key"] = "key", ["target"] = "target" },
                    new Dictionary<string, string?> { ["id"] = id, ["key"] = "a", ["target"] = target }), "written"), default);
            Assert.Equal(["stale", "written"], (await Task.WhenAll(ChangeAsync("2"), ChangeAsync("3"))).Order(StringComparer.Ordinal));
            Assert.NotEqual(read, await VersionAsync());

            // what a refused write did is undone
            var now = await VersionAsync();
            await versions.HoldAsync<string>(h.Key(model), int.Parse(id, CultureInfo.InvariantCulture), Roles, "tester", _ => null, async () =>
            {
                Assert.True((await h.UpdateAsync(model, new JsonObject { ["key"] = "key", ["target"] = "target" },
                    new Dictionary<string, string?> { ["id"] = id, ["key"] = "b", ["target"] = "9" })).Ok);
                return (ActionOutcome.NotPermitted, "refused");
            }, default);
            Assert.Equal(now, await VersionAsync());
            Assert.Null(await versions.OfAsync(h.Key(model), 2_000_000_000, Roles, "tester", default));
        }
    }
}
