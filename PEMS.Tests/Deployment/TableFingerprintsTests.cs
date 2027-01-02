using PEMS.Persistence.Initialization;
using Table = PEMS.Persistence.Initialization.TableFingerprints.Table;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-414: what counts as lost between two moments of a database. Made-up tables only.</summary>
public sealed class TableFingerprintsTests
{
    private static Table Rows(long rows, params (string Name, string Type, long? Checksum)[] columns) => new(rows, columns.ToDictionary(c => c.Name, c => (c.Type, c.Checksum)));

    private static IReadOnlyList<string> Lost(Table before, Table? after, Func<string, string?, bool>? meant = null)
        => TableFingerprints.Lost(new Dictionary<string, Table> { ["desk.task"] = before }, after is null ? new Dictionary<string, Table>() : new() { ["desk.task"] = after }, meant);

    private static readonly Table Before = Rows(2, ("name", "nvarchar(0,0)", 5), ("size", "int(10,0)", 7));

    [Fact]
    public void A_table_rows_a_column_and_other_values_are_lost()
    {
        Assert.Equal(["desk.task: the table is gone"], Lost(Before, null));
        Assert.Equal(["desk.task: 2 rows before, 1 now"], Lost(Before, Rows(1, ("name", "nvarchar(0,0)", 5))));
        Assert.Equal(["desk.task.name: other values", "desk.task.size: the column is gone"], Lost(Before, Rows(2, ("name", "nvarchar(0,0)", 6))));
    }

    [Fact]
    public void What_lies_in_the_archive_now_is_not_lost()   // SCRUM-1584
    {
        var before = new Dictionary<string, Table> { ["desk.task"] = Before };
        Assert.Empty(TableFingerprints.Lost(before, new Dictionary<string, Table> { ["archive.desk.task"] = Before }));
        Assert.Empty(TableFingerprints.Lost(before, new Dictionary<string, Table> { ["desk.task"] = Before with { Rows = 1 }, ["archive.desk.task"] = Before with { Rows = 1 } }));
        Assert.Equal(["desk.task: 2 rows before, 0 now"],
            TableFingerprints.Lost(before, new Dictionary<string, Table> { ["desk.task"] = Before with { Rows = 0 }, ["archive.desk.task"] = Before with { Rows = 1 } }));
    }

    [Fact]
    public void A_statement_of_a_migration_means_the_column_it_names_with_its_table()
    {
        var meant = TableFingerprints.NamedIn(TableFingerprints.Batches("UPDATE [desk].[task] SET [size] = 1;\r\nGO\r\n\r\nDROP TABLE [desk].[old];\nGO\n"));
        Assert.Equal((true, false, false, true), (meant("desk.task", "size"), meant("desk.task", "name"), meant("desk.task", null), meant("desk.old", null)));
    }

    [Fact]
    public void A_new_column_new_rows_another_type_and_what_was_meant_are_not()
    {
        Assert.Empty(Lost(Before, Rows(2, ("name", "nvarchar(0,0)", 5), ("size", "int(10,0)", 7), ("due", "date(10,0)", null))));
        Assert.Empty(Lost(Before, Rows(3, ("name", "nvarchar(0,0)", 9), ("size", "int(10,0)", 9))));
        Assert.Empty(Lost(Before, Rows(2, ("name", "nvarchar(0,0)", 5), ("size", "bigint(19,0)", 9))));
        Assert.Empty(Lost(Before, Rows(2, ("name", "nvarchar(0,0)", 5)), (_, column) => column == "size"));
        Assert.Empty(Lost(Before, null, (_, column) => column is null));
    }
}
