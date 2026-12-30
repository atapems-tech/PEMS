using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Application.Numbering;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>A number is raised by one atomic UPDATE...OUTPUT in the database, never by reading a count and writing it back. Because EnableRetryOnFailure is on,
/// this runs in its own transaction inside CreateExecutionStrategy, so a retry does not raise the number twice.</summary>
public class NumberingService : INumberingService
{
    private readonly PEMSDbContext _context;

    private sealed record Config(string Prefix, int PadWidth, bool IncludeScope);

    /// <summary>
    /// The next value of the counter <paramref name="documentType"/> inside <paramref name="scopeKey"/>. A counter is made on first use
    /// (its row appears in the counters table), so a definition's <c>{counter:type:scope}</c> token needs no entry in this file; the caller builds the text
    /// around the value.
    /// </summary>
    public async Task<int> GetNextValueAsync(string documentType, string scopeKey)
    {
        if (string.IsNullOrWhiteSpace(scopeKey)) throw new ArgumentException("A scope key is required.", nameof(scopeKey));
        if (string.IsNullOrWhiteSpace(documentType)) throw new ArgumentException("A counter type is required.", nameof(documentType));
        return await NextValueAsync(documentType, scopeKey, new Config(Prefix(documentType), 1, true));
    }

    public async Task RaiseValueAsync(string documentType, string scopeKey, int floor)
        => await _context.Database.ExecuteSqlRawAsync(
            "UPDATE NumberingSequences SET CurrentValue = {0} WHERE DocumentType = {1} AND ScopeKey = {2} AND CurrentValue < {0}",
            floor, documentType, scopeKey);

    public NumberingService(PEMSDbContext context)
    {
        _context = context;
    }

    private static string Prefix(string documentType) => documentType.Length <= 20 ? documentType : documentType[..20];

    public async Task<string> ResolveNumberAsync(string documentType, string? enteredNumber, int? projectId = null, int? disciplineId = null)
    {
        var scheme = await ActiveSchemeAsync(documentType);
        var entered = enteredNumber?.Trim() ?? string.Empty;
        // without an active scheme the typed number counts (the caller refuses an empty one, and the form marks the field as required)
        if (scheme == null)
            return entered;
        // an active scheme without manual entry ignores a typed number, such as one from an old form or a changed request
        if (entered.Length > 0 && scheme.AllowManualEntry)
            return entered;
        return await NextFromSchemeAsync(scheme, await ContextForAsync(projectId, disciplineId));
    }

    public async Task<NextNumber?> NextNumberAsync(string documentType)
    {
        if (await ActiveSchemeAsync(documentType) is not { } scheme) return null;
        var now = Clock.Now;
        if (scheme.Pattern.Contains(NumberingPattern.Project) || scheme.Pattern.Contains(NumberingPattern.Discipline))
            return new NextNumber(NumberingPattern.Shape(scheme, now), scheme.AllowManualEntry);
        var scope = NumberingPattern.ScopeKey(scheme, now, NumberingContext.Empty);
        var last = await _context.NumberingSequences.AsNoTracking().Where(x => x.DocumentType == documentType && x.ScopeKey == scope)
            .Select(x => (int?)x.CurrentValue).FirstOrDefaultAsync() ?? 0;
        return new NextNumber(NumberingPattern.Format(scheme, now, NumberingContext.Empty, last + 1), scheme.AllowManualEntry);
    }

    /// <summary>The codes of the project and the discipline for the tokens of a scheme.</summary>
    public async Task<NumberingContext> ContextForAsync(int? projectId, int? disciplineId)
    {
        var project = projectId is int p ? await _context.Projects.AsNoTracking().Where(x => x.ProjectId == p).Select(x => x.ProjectCode)
            .FirstOrDefaultAsync() : null;
        var discipline = disciplineId is int d ? await _context.Disciplines.AsNoTracking().Where(x => x.DisciplineId == d).Select(x => x.Code)
            .FirstOrDefaultAsync() : null;
        return new NumberingContext(project, discipline);
    }

    private Task<NumberingScheme?> ActiveSchemeAsync(string documentType) =>
        _context.NumberingSchemes.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentType == documentType && x.IsActive);

    /// <summary>Raises the counter of the scheme's scope and builds the number. Whether a record already has it is asked by the caller, who knows the model
    /// (<c>RecordNumbers.NextFreeAsync</c>).</summary>
    private async Task<string> NextFromSchemeAsync(NumberingScheme scheme, NumberingContext context)
    {
        var now = Clock.Now;
        var config = new Config(Prefix(scheme.DocumentType), scheme.PadWidth, false);
        return NumberingPattern.Format(scheme, now, context, await NextValueAsync(scheme.DocumentType,
            NumberingPattern.ScopeKey(scheme, now, context), config));
    }

    private async Task<int> NextValueAsync(string documentType, string scope, Config config)
    {
        int value;
        if (_context.Database.CurrentTransaction != null)
        {
            // A7 (no gaps): the caller has an open transaction that also saves the document. The counter is raised in it, so when the save fails the number
            // goes back too. The counter row stays locked until the commit, so saves at the same time wait for each other and never get the same number. The
            // caller itself must run inside CreateExecutionStrategy().ExecuteAsync: nothing is retried or committed here.
            value = await IncrementAsync(documentType, scope, config, ambient: true);
        }
        else
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            value = await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    var next = await IncrementAsync(documentType, scope, config);
                    await transaction.CommitAsync();
                    return next;
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            });
        }
        return value;
    }

    private async Task<int> IncrementAsync(string documentType, string scope, Config config, bool ambient = false)
    {
        const int maxAttempts = 3;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var updated = await _context.Database.SqlQueryRaw<int>(
                "UPDATE NumberingSequences SET CurrentValue = CurrentValue + 1 " +
                "OUTPUT INSERTED.CurrentValue " +
                "WHERE DocumentType = {0} AND ScopeKey = {1}",
                documentType, scope).ToListAsync();

            if (updated.Count > 0)
                return updated[0];

            try
            {
                _context.NumberingSequences.Add(new NumberingSequence
                {
                    DocumentType = documentType,
                    ScopeKey = scope,
                    CurrentValue = 1,
                    Prefix = config.Prefix,
                    PadWidth = config.PadWidth,
                    IncludeScopeInFormat = config.IncludeScope
                });

                await _context.SaveChangesAsync();
                return 1;
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex) && attempt < maxAttempts && !ambient)
            {
                _context.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException(
            Say("numbering.numberingFailedAfterAttempts", documentType, scope, maxAttempts));
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is Microsoft.Data.SqlClient.SqlException sqlEx
            && (sqlEx.Number == 2601 || sqlEx.Number == 2627);
    }
}
