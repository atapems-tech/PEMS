using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Persistence.Definitions;

/// <summary>
/// One change of what a database of an earlier version holds, run once before this version ships its definitions, in one transaction. It is recorded as an
/// <see cref="AppliedPackage"/> of kind <see cref="Kind"/> under its name. The way back: before the first step it keeps which version of each definition is
/// served, and for everything a step changes the statement that undoes it, in <c>[dbo].[ConversionUndo]</c>; tools/definitions/conversion-undo.sql runs them
/// from the last to the first.
/// </summary>
public abstract class ConversionStep(string name)
{
    public const string Kind = "conversion";

    private const string UndoTable = """
        IF OBJECT_ID(N'[dbo].[ConversionUndo]', N'U') IS NULL
          CREATE TABLE [dbo].[ConversionUndo] ([Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_ConversionUndo] PRIMARY KEY, [Step] nvarchar(64) NOT NULL,
            [Undo] nvarchar(max) NOT NULL, [Old] nvarchar(max) NULL);
        """;

    private const string KeepServed = """
        IF NOT EXISTS (SELECT 1 FROM [dbo].[ConversionUndo] WHERE [Step] = N'rows')
          INSERT INTO [dbo].[ConversionUndo] ([Step], [Undo], [Old]) VALUES (N'rows', N'', (SELECT
            (SELECT MAX([DefinitionVersionId]) FROM [dbo].[DefinitionVersions]) AS [last],
            (SELECT [DefinitionId] AS [id], [PublishedVersionId] AS [published], [ShippedVersionId] AS [shipped], [IsCustomized] AS [customized],
              [TitleJson] AS [title], [DescriptionJson] AS [description] FROM [dbo].[Definitions] FOR JSON PATH) AS [definitions],
            (SELECT [DefinitionVersionId] AS [id], [Status] AS [status] FROM [dbo].[DefinitionVersions] WHERE [Status] <> 3 FOR JSON PATH) AS [versions]
            FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));
        """;

    public string Name => name;

    protected PEMSDbContext Db { get; private set; } = null!;
    protected ILogger? Log { get; private set; }

    /// <summary>What it did, in a few words.</summary>
    protected abstract Task<string> ConvertAsync(CancellationToken ct);

    /// <summary>Runs the steps this database has not had yet, in their order; true when one changed something. A database without a definition has nothing to
    /// convert.</summary>
    public static async Task<bool> RunAsync(PEMSDbContext db, IReadOnlyList<ConversionStep> steps, ILogger? log, CancellationToken ct = default)
    {
        var done = await db.AppliedPackages.AsNoTracking().Where(p => p.Kind == Kind && p.Succeeded).Select(p => p.PackageHash).ToListAsync(ct);
        var empty = !await db.Definitions.AnyAsync(ct);
        var wait = db.Database.IsRelational() ? db.Database.GetCommandTimeout() : null;
        foreach (var step in steps.Where(s => !done.Contains(s.Name)))
        {
            if (db.Database.IsRelational()) db.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));   // it reads every table once
            (step.Db, step.Log) = (db, log);
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var all = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
                if (db.Database.IsSqlServer()) await AdminDb.ExecuteAsync(db, UndoTable, [], ct);
                if (db.Database.IsSqlServer() && !empty) await AdminDb.ExecuteAsync(db, KeepServed, [], ct);
                var told = empty ? "Nothing to convert." : await step.ConvertAsync(ct);
                db.AppliedPackages.Add(new AppliedPackage { Kind = Kind, PackageHash = step.Name, Succeeded = true, AppliedBy = "system", Summary = told });
                foreach (var stamp in await db.DefinitionStamps.ToListAsync(ct)) stamp.Value++;   // the other instances read again
                await db.SaveChangesAsync(ct);
                if (all is not null) await all.CommitAsync(ct);
                log?.LogInformation("Conversion {Step}: {Told}", step.Name, told);
            });
            db.ChangeTracker.Clear();
        }
        if (db.Database.IsRelational()) db.Database.SetCommandTimeout(wait);
        return !empty && steps.Any(s => !done.Contains(s.Name));
    }

    /// <summary>The definitions a customer made, changed or has a draft of, with every version.</summary>
    protected Task<List<Definition>> OfCustomersAsync(CancellationToken ct)
        => Db.Definitions.Include(d => d.Versions).Where(d => d.IsCustomized || d.Origin == DefinitionOrigin.Customer
            || d.Versions.Any(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated)).ToListAsync(ct);

    /// <summary>The row is served no more, and has no open draft; its versions stay.</summary>
    protected static void Unpublish(Definition def)
    {
        foreach (var version in def.Versions.Where(v => v.DefinitionVersionId == def.PublishedVersionId
            || v.Status is DefinitionStatus.Draft or DefinitionStatus.Validated))
            (version.Status, version.RetiredAtUtc) = (DefinitionStatus.Retired, Clock.UtcNow);
        def.PublishedVersionId = null;
        def.Revision++;
    }

    /// <summary>The version holds this payload; false when it did already.</summary>
    protected static bool Write(DefinitionVersion version, string payload)
    {
        var text = DefinitionService.Canonical(payload);
        if (text == version.PayloadJson) return false;
        version.PayloadJson = text;
        version.ContentHash = DefinitionSectionIndex.Hash(text);
        version.Revision++;
        return true;
    }

    /// <summary>Runs a statement and keeps the one that undoes it, both with the same parameters.</summary>
    protected async Task<int> DoAsync(string sql, string undo, IReadOnlyList<(string Name, string Value)> values, CancellationToken ct)
    {
        string Filled(string text)
            => values.Aggregate(text, (now, v) => now.Replace("@" + v.Name, "N'" + v.Value.Replace("'", "''") + "'", StringComparison.Ordinal));
        var rows = await AdminDb.ExecuteAsync(Db, Filled(sql), [], ct);
        if (rows != 0) await KeepAsync(Db, Name, Filled(undo), null, ct);
        return rows;
    }

    /// <summary>Writes one value and keeps the one that stood there.</summary>
    protected async Task ChangeAsync(string table, string column, string where, string old, string now, CancellationToken ct)
    {
        await AdminDb.ExecuteAsync(Db, $"UPDATE {table} SET {column} = @p0 WHERE {where};", [now], ct);
        await KeepAsync(Db, Name, $"UPDATE {table} SET {column} = @old WHERE {where};", old, ct);
    }

    /// <summary>Keeps the statement that undoes a change, with the value it puts back (<c>@old</c>).</summary>
    internal static Task KeepAsync(PEMSDbContext db, string step, string undo, string? old, CancellationToken ct)
        => AdminDb.ExecuteAsync(db, "INSERT INTO [dbo].[ConversionUndo] ([Step], [Undo], [Old]) VALUES (@p0, @p1, @p2);", [step, undo, old], ct);

    /// <summary>Saves the changed rows and keeps the old value of every changed column. A new definition or version is served no more after an undo; its row
    /// stays.</summary>
    protected async Task SaveAsync(CancellationToken ct)
    {
        if (!Db.Database.IsSqlServer()) { await Db.SaveChangesAsync(ct); return; }
        var changed = Db.ChangeTracker.Entries().Where(e => e.State == EntityState.Modified)
            .SelectMany(e => e.Properties.Where(p => p.IsModified && !p.Metadata.IsPrimaryKey())
                .Select(p => (Undo: $"UPDATE {Table(e)} SET {Column(p.Metadata)} = @old WHERE {Key(e)};", Old: Text(p.OriginalValue)))).ToList();
        await Db.SaveChangesAsync(ct);
        foreach (var (undo, old) in changed) await KeepAsync(Db, Name, undo, old, ct);
    }

    private static string Table(EntityEntry row) => $"[{row.Metadata.GetSchema() ?? "dbo"}].[{row.Metadata.GetTableName()}]";

    private static string Key(EntityEntry row)
    {
        var key = row.Metadata.FindPrimaryKey()!.Properties[0];
        return $"{Column(key)} = N'{Text(row.Property(key).CurrentValue)}'";
    }

    private static string Column(IProperty property) => $"[{property.GetColumnName()}]";

    private static string? Text(object? value) => value switch
    {
        null => null,
        DateTime at => at.ToString("O", CultureInfo.InvariantCulture),
        bool on => on ? "1" : "0",
        Enum one => Convert.ToInt32(one, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}
