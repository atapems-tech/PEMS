using System.Globalization;
using PEMS.Web.Security;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2c): the way the shell reads a count a data source definition already gives (a badge of the side menu), as the signed-in user. The rights and the row access are those of the
/// definition (<see cref="DataSourceExecutor"/>); a source the user may not read counts nothing.
/// </summary>
public interface IDefinedReads
{
    /// <summary>The first row's <c>count</c> column of the data source <paramref name="key"/> (an aggregate source); 0 when there is no row.</summary>
    Task<int> CountAsync(string key, CancellationToken ct = default);
}

public sealed class DefinedReads(DataSourceExecutor sources, ICurrentUserService user) : IDefinedReads
{
    public async Task<int> CountAsync(string key, CancellationToken ct = default)
    {
        var result = await sources.QueryAsync(key, [new("pageSize", "1")], CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, user.Roles, user.UserName, "core", ct);
        return result.Status == DataStatus.Ok && result.Items?.FirstOrDefault() is IReadOnlyDictionary<string, object?> row
            ? Convert.ToInt32(row.GetValueOrDefault("count") ?? 0, CultureInfo.InvariantCulture)
            : 0;
    }
}
