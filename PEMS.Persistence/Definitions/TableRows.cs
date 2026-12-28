using System.Globalization;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>One column of a table as the database has it.</summary>
/// <param name="Type">The type of its value; one of a column that may be empty is nullable.</param>
/// <param name="IsRequired">Whether every row has a value.</param>
/// <param name="IsMade">Whether the database gives the value itself.</param>
public sealed record TableColumn(string Name, Type Type, bool IsRequired, int? MaxLength = null, bool HasDefault = false, bool IsMade = false)
{
    public bool IsText => Type == typeof(string);
    private Type Plain => Nullable.GetUnderlyingType(Type) ?? Type;

    /// <summary>The value in the type of the column; nothing in a column that needs a value is the empty value of its type.</summary>
    public object? Fit(object? value)
        => value is null ? Empty : Plain.IsInstanceOfType(value) ? value : Convert.ChangeType(value, Plain, CultureInfo.InvariantCulture);

    public object? Empty => !IsRequired ? null : IsText ? "" : Activator.CreateInstance(Plain);

    /// <summary>What a new row has here when nobody said: an active row, made now, else what the database gives by itself.</summary>
    public object? AtFirst => !IsRequired ? null : Name == "IsActive" ? true : Plain == typeof(DateTime) ? Clock.Now : HasDefault ? null : Empty;
}

/// <summary>The rows of the table a definition names (<see cref="NamedTable"/>), by the names of its columns without telling upper from lower case; a secret
/// column is not one of them. A write stamps who and when and leaves the same rows in the audit log as a save of the context.</summary>
public abstract class TableRows(NamedTable table, IEnumerable<TableColumn> columns)
{
    public NamedTable Table => table;
    public string Name => table.Name;
    public IReadOnlyDictionary<string, TableColumn> Columns { get; } = columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The column of this name; an error the caller tells the installer when the table has none.</summary>
    public TableColumn Column(string name) => Columns.GetValueOrDefault(name) ?? throw new InvalidOperationException($"{name} is not a column of {Name}.");

    /// <summary>The asked columns of the rows that hold the values of <paramref name="where"/>, all columns when none is asked for, in the order of their
    /// key. The key is always among them.</summary>
    public abstract Task<List<Dictionary<string, object?>>> ReadAsync(IReadOnlyCollection<string> names, IReadOnlyDictionary<string, object?> where,
        CancellationToken ct);

    public Task<List<Dictionary<string, object?>>> ReadAsync(CancellationToken ct) => ReadAsync([], new Dictionary<string, object?>(), ct);

    /// <summary>Adds a row and answers its key; a column nobody gave has its first value.</summary>
    public abstract Task<int> InsertAsync(IReadOnlyDictionary<string, object?> values, CancellationToken ct);

    /// <summary>Gives the row of a key new values; one that has them already is left as it is.</summary>
    public abstract Task UpdateAsync(int id, IReadOnlyDictionary<string, object?> values, CancellationToken ct);

    public int KeyOf(IReadOnlyDictionary<string, object?> row) => Convert.ToInt32(row[table.Key!], CultureInfo.InvariantCulture);
}
