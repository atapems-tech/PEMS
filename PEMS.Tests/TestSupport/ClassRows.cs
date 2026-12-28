using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>The rows of a table in the memory of a test, by the class the test database has for it; <see cref="SqlTableRows"/> is the same on SQL Server.</summary>
public sealed class ClassRows : TableRows
{
    private readonly PEMSDbContext _db;
    private readonly IEntityType _type;

    private ClassRows(PEMSDbContext db, IEntityType type, string key, IReadOnlyList<TableColumn> columns)
        : base(new NamedTable(type.ClrType.Name, "dbo", type.ClrType.Name, key, columns.ToDictionary(c => c.Name, c => c.Type)), columns) => (_db, _type) = (db, type);

    public static ClassRows? Of(PEMSDbContext db, string? name)
    {
        if (db.Model.GetEntityTypes().FirstOrDefault(t => t.ClrType.Name == name) is not { } type || type.FindPrimaryKey()?.Properties is not [var key, ..]) return null;
        return new ClassRows(db, type, key.Name, type.GetProperties().Where(p => p.PropertyInfo is not null && !p.IsSecret())
            .Select(p => new TableColumn(p.Name, p.ClrType, !p.IsNullable, p.GetMaxLength())).ToList());
    }

    public override Task<List<Dictionary<string, object?>>> ReadAsync(IReadOnlyCollection<string> names, IReadOnlyDictionary<string, object?> where, CancellationToken ct)
    {
        var asked = (names.Count == 0 ? Columns.Values : names.Append(Table.Key!).Select(Column)).Distinct().ToList();
        var all = (IQueryable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(_type.ClrType).Invoke(_db, null)!;
        return Task.FromResult(all.AsEnumerable().Where(e => where.All(w => Same(Value(e, w.Key), Column(w.Key).Fit(w.Value)))).OrderBy(e => (int)Value(e, Table.Key!)!)
            .Select(e => asked.ToDictionary(c => c.Name, c => Value(e, c.Name), StringComparer.OrdinalIgnoreCase)).ToList());
    }

    public override async Task<int> InsertAsync(IReadOnlyDictionary<string, object?> values, CancellationToken ct)
    {
        var row = Activator.CreateInstance(_type.ClrType)!;
        _db.Add(Given(row, values));
        await _db.SaveChangesAsync(ct);
        return (int)Value(row, Table.Key!)!;
    }

    public override async Task UpdateAsync(int id, IReadOnlyDictionary<string, object?> values, CancellationToken ct)
    {
        if (await _db.FindAsync(_type.ClrType, [id], ct) is { } row) Given(row, values);
        await _db.SaveChangesAsync(ct);
    }

    private object Given(object row, IReadOnlyDictionary<string, object?> values)
    {
        foreach (var (name, value) in values) _type.ClrType.GetProperty(Column(name).Name)!.SetValue(row, Column(name).Fit(value));
        return row;
    }

    private object? Value(object row, string name) => _type.ClrType.GetProperty(Column(name).Name)!.GetValue(row);

    private static bool Same(object? a, object? b) => a is string x && b is string y ? string.Equals(x, y, StringComparison.OrdinalIgnoreCase) : Equals(a, b);
}
