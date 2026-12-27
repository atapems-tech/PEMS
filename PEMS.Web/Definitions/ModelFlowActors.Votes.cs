using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Application.ActorResolution;

namespace PEMS.Web.Definitions;

/// <summary>The votes of a step: the lines, the slots and what each voter may still do.</summary>
public static partial class ModelFlowActors
{
    /// <summary>The state of a vote status with no participant.</summary>
    public const string NoParticipants = "NO_PARTICIPANTS";

    public static readonly TranslatableText NoVote = Msg(
        "You have no vote on this step, or you have already voted.", "در این گام رأی ندارید، یا قبلاً رأی داده‌اید.");

    public const string VoteInsert = """
        INSERT INTO [admin].[workflow-vote] ([task], [module], [model], [record], [status], [participant], [decision], [created-by])
        VALUES (@p0, @p1, @p2, @p3, @p4, @p5, N'Pending', @p6);
        """;

    public const string VoteSelect = """
        SELECT v.[id], v.[participant], v.[decision], v.[who], v.[when] FROM [admin].[workflow-vote] v JOIN [admin].[workflow-task] t ON t.[id] = v.[task]
        WHERE t.[module] = @p0 AND t.[model] = @p1 AND t.[record] = @p2 AND t.[status] = @p3 AND t.[closed-at] IS NULL ORDER BY v.[id];
        """;

    public const string VoteCast = """
        UPDATE [admin].[workflow-vote] SET [decision] = @p1, [comment] = @p2, [who] = @p3, [when] = SYSUTCDATETIME(),
        [updated-at] = SYSUTCDATETIME(), [updated-by] = @p3
        WHERE [id] = @p0 AND [decision] = N'Pending';
        """;

    /// <summary>The value of a step that names the role whose vote is cast, for a user who votes in more than one.</summary>
    public const string VoteAs = "voteAs";

    /// <summary>The roles a user votes with: <paramref name="roles"/>, or only the one <paramref name="voteAs"/> names. It narrows, a role the user does not
    /// hold gives none.</summary>
    public static IReadOnlyCollection<string> VoteRoles(IReadOnlyCollection<string> roles, string? voteAs)
        => string.IsNullOrWhiteSpace(voteAs) ? roles : roles.Where(r => string.Equals(r, voteAs.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>
    /// the pending vote <paramref name="userName"/> casts: the first pending participant it is (its role, its user name or its employee); null when it has none
    /// or has already voted on this entry (a participant votes once). With <paramref name="perRole"/> a user votes once for each pending role slot it holds
    /// (the old line per role).
    /// </summary>
    public static VoteSlot? Slot(IReadOnlyList<VoteSlot> slots, string? userName, IReadOnlyCollection<string> roles, int? employee, bool perRole = false,
        string? member = null)
    {
        if (userName is null) return null;
        if (!perRole && slots.Any(s => s.Decision != "Pending" && IsUser(s.Who))) return null;
        return slots.FirstOrDefault(s => s.Decision == "Pending" && IsMine(s.Participant));

        bool IsUser(string? name) => string.Equals(name, userName, StringComparison.OrdinalIgnoreCase);

        bool IsMine(string participant)
        {
            if (participant.StartsWith("role:", StringComparison.Ordinal)) return roles.Contains(participant[5..], StringComparer.OrdinalIgnoreCase);
            if (participant.StartsWith("user:", StringComparison.Ordinal)) return IsUser(participant[5..]);
            if (employee is { } e && participant == "employee:" + e.ToString(CultureInfo.InvariantCulture)) return true;
            // the group of the employee's value
            return member is not null && string.Equals(participant, FlowVoteEach.Prefix + member, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// the value of the <see cref="FlowVoteEach.Match"/> property of the actor's employee (an active one when the voters name an
    /// <see cref="FlowVoteEach.Active"/> property), which names the voter group the actor belongs to; null for no employee, an unknown entity or property, or
    /// an inactive employee (fail closed). The entity is read through the database model, never as free text.
    /// </summary>
    public static async Task<string?> MemberAsync(PEMSDbContext db, FlowVoteEach each, int? employee, CancellationToken ct)
    {
        if (employee is not { } id || RecordWhere.EntityKeyTable(each.Entity) is not { } table || !table.Columns.TryGetValue(each.Match, out var column))
            return null;
        var active = "";
        if (each.Active is { } flag)
        {
            if (!table.Columns.TryGetValue(flag, out var activeColumn)) return null;
            active = $" AND {activeColumn} = 1";
        }
        var value = await RecordDb.ScalarAsync(db, $"SELECT TOP (1) {column} FROM {table.Table} WHERE {table.Key} = @p0{active};", [id], ct);
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// the review list of a record: the lines of the newest task of the flow's first vote status (open or closed, as the old review list kept its lines), as
    /// rows <c>value</c> (the voter group's value, a role or user), <c>title</c> (the label of the title entity's row for the value, else the value),
    /// <c>status</c> (Pending, Approve, Comment, Reject), <c>by</c> and <c>at</c>. Empty when the flow has no vote or none was opened.
    /// </summary>
    public static async Task<List<object>> VoteLinesAsync(PEMSDbContext db, ModelFlow flow, RecordType type, int id, CancellationToken ct)
    {
        if (flow.Statuses.FirstOrDefault(s => s.Vote is not null) is not { } status || !RecordSql.IsModelKey(type.FlowKey, out var module, out var model))
            return [];
        var lines = await RecordDb.RowsAsync(db, """
            SELECT v.[participant], v.[decision], v.[who], v.[when] FROM [admin].[workflow-vote] v JOIN [admin].[workflow-task] t ON t.[id] = v.[task]
            WHERE t.[module] = @p0 AND t.[model] = @p1 AND t.[record] = @p2 AND t.[status] = @p3
              AND t.[id] = (SELECT MAX(t2.[id]) FROM [admin].[workflow-task] t2
              WHERE t2.[module] = @p0 AND t2.[model] = @p1 AND t2.[record] = @p2 AND t2.[status] = @p3) ORDER BY v.[id];
            """, [module, model, id, status.Slug], ["participant", "decision", "who", "when"], ct);
        var shown = lines.Select(line =>
        {
            var participant = line["participant"] as string ?? "";
            return (Value: participant[(participant.IndexOf(':') + 1)..], IsGroup: participant.StartsWith(FlowVoteEach.Prefix, StringComparison.Ordinal),
                Line: line);
        }).ToList();
        var titles = await TitlesAsync(db, status.Vote!.Each, shown.Where(v => v.IsGroup).Select(v => v.Value), ct);
        return shown.Select(v => (object)new Dictionary<string, object?>
        {
            ["value"] = v.Value, ["title"] = v.IsGroup ? titles.GetValueOrDefault(v.Value, v.Value) : v.Value,
            ["status"] = v.Line["decision"], ["by"] = v.Line["who"], ["at"] = v.Line["when"],
        }).ToList();
    }

    /// <summary>The labels of the voter groups in their title entity, by the value of the group; without the ones that have none.</summary>
    private static async Task<Dictionary<string, string>> TitlesAsync(PEMSDbContext db, FlowVoteEach? each, IEnumerable<string> values, CancellationToken ct)
    {
        var keys = values.Where(v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out _)).Distinct(StringComparer.Ordinal)
            .Select(v => (object?)int.Parse(v, CultureInfo.InvariantCulture)).ToList();
        if (keys.Count == 0 || each is not { TitleEntity: { } entity, TitleLabel: { } label }) return [];
        if (RecordWhere.EntityKeyTable(entity) is not { } table || !table.Columns.TryGetValue(label, out var title)) return [];
        var rows = await RecordDb.RowsAsync(db, $"SELECT {table.Key}, {title} FROM {table.Table} WHERE {table.Key} IN ({RecordDb.Marks(keys)});", keys,
            ["key", "title"], ct);
        return rows.Where(r => r["title"] is string { Length: > 0 })
            .ToDictionary(r => Convert.ToString(r["key"], CultureInfo.InvariantCulture)!, r => (string)r["title"]!, StringComparer.Ordinal);
    }

    /// <summary>The votes of the open task of <paramref name="status"/>.</summary>
    public static async Task<IReadOnlyList<VoteSlot>> SlotsAsync(PEMSDbContext db, RecordType type, int id, string status, CancellationToken ct)
    {
        RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
        var rows = await RecordDb.RowsAsync(db, VoteSelect, [module, model, id, status], ["id", "participant", "decision", "who", "when"], ct);
        return rows.Select(r => new VoteSlot(Convert.ToInt32(r["id"], CultureInfo.InvariantCulture), r["participant"] as string ?? "", r["decision"] as string
            ?? "Pending", r["who"] as string, r["when"] as DateTime?)).ToList();
    }
}
