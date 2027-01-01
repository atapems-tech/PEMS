using Microsoft.EntityFrameworkCore;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1450: a decimal field of an adopted table says the size of its column, so a form neither rounds in silence nor refuses a digit the column
/// holds.</summary>
public class DecimalSizesShippedTests
{
    private sealed record Size(string Name, string Type);

    [Fact]
    [Trait("Category", "RequiresSqlServer")]
    public async Task Every_decimal_field_of_an_adopted_table_says_the_size_of_its_column()
    {
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        var columns = (await db.Database.SqlQueryRaw<Size>("""
            SELECT CONCAT(QUOTENAME(TABLE_SCHEMA), '.', QUOTENAME(TABLE_NAME), '.', QUOTENAME(COLUMN_NAME)) AS [Name],
                CONCAT('decimal(', NUMERIC_PRECISION, ',', NUMERIC_SCALE, ')') AS [Type]
            FROM INFORMATION_SCHEMA.COLUMNS WHERE DATA_TYPE = 'decimal'
            """).ToListAsync()).ToDictionary(c => c.Name, c => c.Type);

        var wrong = new List<string>();
        var compared = 0;
        foreach (var key in ShippedDefinitions.Keys("model"))
        {
            var type = ShippedModels.Bound(key);
            if (type.Adopt is null || ModelAdoptions.TableOf(key) is not { } table) continue;
            foreach (var field in type.Fields.Where(f => f.Type == "decimal" && f.Rollup is null))
                if (columns.TryGetValue($"{table.Table}.{table.Columns.GetValueOrDefault(field.Name)}", out var column))
                {
                    compared++;
                    if (column != field.SqlType) wrong.Add($"{key}.{field.Name}: {field.SqlType}, its column {column}");
                }
        }
        Assert.Empty(wrong);
        Assert.True(compared > 80, $"only {compared} fields were compared");
    }
}
