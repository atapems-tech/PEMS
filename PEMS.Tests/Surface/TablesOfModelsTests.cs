using System.Text.Json;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Surface;

/// <summary>The table of every shipped model that keeps rows customers already have: with another name the page would open a new, empty table. A new model gets its line in
/// <c>tables-of-models.json</c>; a line changes only together with a conversion of the stored rows.</summary>
public sealed class TablesOfModelsTests
{
    [Fact]
    public void Each_model_stands_on_the_table_that_holds_its_stored_rows()
    {
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(SurfaceParityTests.Folder, "tables-of-models.json")))!;
        var now = ShippedDefinitions.All("model").Where(m => m.Payload["adopt"] is not null).ToDictionary(m => m.Key, m =>
        {
            var adopt = m.Payload["adopt"]!;
            var table = adopt["table"];
            return (string?)adopt["entity"] ?? string.Join('.', new[] { (string?)table!["schema"], (string?)table["name"] }.Where(p => p is not null));
        });

        Assert.Equal(expected.OrderBy(t => t.Key, StringComparer.Ordinal), now.OrderBy(t => t.Key, StringComparer.Ordinal), (a, b) => a.Key == b.Key && a.Value == b.Value);
    }
}
