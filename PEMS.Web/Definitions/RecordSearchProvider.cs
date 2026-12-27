using System.Globalization;
using PEMS.Application.DTOs;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Shared.Search;
using PEMS.Web.Security;

namespace PEMS.Web.Definitions;

/// <summary>
/// the rows of every record type and model that declares <c>search</c>, in the global search. The central check lets any signed-in user ask; the provider
/// itself answers only from the types the user may read, with their row access, active rows and fixed filter, so it is never wider than the record grid of the
/// same type. A search with a <c>type</c> (<see cref="RecordSearchTyped"/>) is a group of its own and answers the pickers of that type.
/// </summary>
public sealed class RecordSearchProvider(IServiceProvider services, ICurrentUserService currentUser,
    IHttpContextAccessor? http = null) : ISearchableEntityProvider, ITypedSearch
{
    /// <summary>The most rows read of one typed search, the rows under which near matches are looked for, the entries asked of the knowledge base and how alike
    /// they must be.</summary>
    private const int MaxTypedRows = 500, FewRows = 5, MaxMeant = 15, MaxSubLabel = 120;
    private const string Mark = "mark";
    private const double Alike = 0.55;

    private (string Term, Task<List<KnowledgeBaseSearchResultDto>> Found)? _meant;

    private static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public string EntityType => "Record";
    public string DisplayName => Language == "fa" ? "رکوردهای ماژول‌ها" : "Module records";
    public SearchAccessRule Access => SearchAccessRule.AnyUser(rowScope: "read permission, rowAccess, active rows and the search.where of each record type");

    private RecordFinder Finder => new(currentUser.Roles, http?.HttpContext?.User.Identity?.Name);

    private CancellationToken Aborted => http?.HttpContext?.RequestAborted ?? CancellationToken.None;

    public async Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchAsync(string query, int page, int pageSize, int? projectId)
    {
        var term = query?.Trim() ?? "";
        if (term.Length < 2 || !currentUser.UserId.HasValue) return ([], 0);
        var hits = new List<GlobalSearchResultItemDto>();
        foreach (var type in await SearchedAsync(Aborted))
            if (type.Search is { Typed: null } spec) hits.AddRange(await FindAsync(type, spec, term, projectId, pick: false, Aborted));
        return Paged(hits.OrderByDescending(h => h.Score).ThenBy(h => h.Label, StringComparer.CurrentCulture), page, pageSize);
    }

    public async Task<IReadOnlyList<TypedSearch>> TypesAsync(CancellationToken ct)
        => (await SearchedAsync(ct)).Where(t => t.Search?.Typed is not null)
            .Select(t => new TypedSearch(t.Search!.Typed!.Type, t.Search.Title?.Resolve(CultureInfo.CurrentUICulture)
            ?? t.Search.Typed.Type, t.Search.Icon, t.Search.Typed.Palette))
            .OrderBy(t => t.Type, StringComparer.Ordinal).ToList();

    public async Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchTypeAsync(string type, string query, int page, int pageSize,
        int? projectId, bool pick, CancellationToken ct)
    {
        var term = query?.Trim() ?? "";
        if (term.Length == 0 || !currentUser.UserId.HasValue) return ([], 0);
        if ((await SearchedAsync(ct)).FirstOrDefault(t => string.Equals(t.Search?.Typed?.Type, type, StringComparison.OrdinalIgnoreCase)) is not { } model)
            return ([], 0);
        var hits = await FindAsync(model, model.Search!, term, projectId, pick, ct);
        return Paged(hits.OrderByDescending(h => h.Score), page, pageSize);   // a stable order: rows of one score keep the order of the definition
    }

    private async Task<IReadOnlyList<RecordType>> SearchedAsync(CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        // the models [m].[x] that declare search too
        return (await registry.AllAsync(ct)).Concat(await registry.ModelsAsync(ct)).Where(t => t.Search is not null).ToList();
    }

    private static (List<GlobalSearchResultItemDto> Items, int TotalCount) Paged(IEnumerable<GlobalSearchResultItemDto> ordered, int page, int pageSize)
    {
        var all = ordered.ToList();
        pageSize = Math.Clamp(pageSize, 1, 100);
        return (all.Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize).ToList(), all.Count);
    }

    /// <summary>The columns one search reads: the names of the select list with their SQL, and which of them are searched, weighed, shown and part of the
    /// address.</summary>
    private sealed record Columns(string Label, IReadOnlyList<(string Field, string Sql)> Subs,
        IReadOnlyList<(string Field, double Weight, string Sql)> Searched, IReadOnlyList<(string Field, string Sql)> Address, string? Mark);

    private async Task<List<GlobalSearchResultItemDto>> FindAsync(RecordType type, RecordSearchSpec spec, string term, int? projectId, bool pick,
        CancellationToken ct)
    {
        var open = pick && spec.Typed is { Pick: true };
        if (!open && !await RecordAccess.CanReadAsync(services, type, currentUser.Roles, ct)) return [];
        try
        {
            var columns = await ColumnsAsync(type, spec, ct);
            if (columns.Searched.Count == 0) return [];
            Task<List<Dictionary<string, object?>>> Read(Action<RecordFilter>? narrow) => ReadAsync(type, spec, columns, open, projectId, narrow, ct);

            var rows = await Read(filter => Matches(filter, spec, columns, term));
            var matched = rows.Select(RecordDb.IdOf).ToHashSet();
            var meant = spec.Typed?.Meaning is { } meaning ? await MeantAsync(meaning, term) : [];
            if (meant.Where(id => !matched.Contains(id)).ToList() is { Count: > 0 } missing)
                rows.AddRange(await Read(filter
                    => filter.Add($"{RecordSql.Sys(type, "id")} IN ({string.Join(", ", missing.Select(id => filter.Param(id)))})")));
            if (spec.Typed is { Near: true } && matched.Count < FewRows && term.Length is >= 2 and <= 25)
            {
                var known = rows.Select(RecordDb.IdOf).ToHashSet();
                rows.AddRange((await Read(null)).Where(row => !known.Contains(RecordDb.IdOf(row))));
            }

            var titles = await TitlesAsync(type, spec, ct);
            return rows.Select(row => Hit(spec, columns, titles, term, row, matched, meant)).OfType<GlobalSearchResultItemDto>().ToList();
        }
        catch (Exception ex) when (ex is GridQueryException or ArgumentException or System.Data.Common.DbException)
        {
            return [];   // a record type whose table or fields are not set up yet answers nothing; the start-up log already names it
        }
    }

    /// <summary>The SQL of the columns. A field the reader may not read is not searched and shows nothing; "lookup.property" is a property of the row a lookup
    /// points to.</summary>
    private async Task<Columns> ColumnsAsync(RecordType type, RecordSearchSpec spec, CancellationToken ct)
    {
        var culture = CultureInfo.CurrentUICulture.Name;
        var hidden = type.HiddenFrom(currentUser.Roles);
        async Task<string?> ViaAsync(string name) => RecordGridProvider.LabelSort(name) is { } via && !hidden.Contains(via.Lookup)
            ? await RecordGridProvider.SearchViaSqlAsync(services, type, via.Lookup, via.Field, currentUser.Roles, ct) : null;
        async Task<string> ShownAsync(string? name)
            => name is null || hidden.Contains(name) ? "NULL" : await ViaAsync(name)
                ?? (RecordGridProvider.LabelSort(name) is null ? RecordFields.Shown(type, name, culture) : "NULL");

        var searched = new List<(string, double, string)>();
        for (var i = 0; i < spec.Fields.Count; i++)
            if (await ViaAsync(spec.Fields[i]) is { } via) searched.Add((spec.Fields[i], spec.Weights?[i] ?? 1, via));
            else if (!hidden.Contains(spec.Fields[i]) && RecordFields.Of(type, spec.Fields[i]) is { IsText: true })
                searched.Add((spec.Fields[i], spec.Weights?[i] ?? 1, RecordSql.Column(type, spec.Fields[i])));

        var labelName = spec.LabelIn(Language) ?? spec.Fields[0];   // the field of the reader's language
        var label = "";
        if (RecordSearchTyped.LabelTemplate(labelName) is { } parts)
        {
            var sql = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in parts) sql[part] = await ShownAsync(part);
            label = RecordSearchTyped.LabelSql(labelName, part => sql[part]);
            if (searched.Count > 0) searched.Add((labelName, 1, label));   // the whole label is searched too: a first and a last name typed together
        }
        else label = await ShownAsync(labelName);

        var subs = new List<(string, string)>();
        foreach (var name in spec.SubLabels ?? [spec.SubLabelIn(Language) ?? ""]) subs.Add((name, await ShownAsync(name.Length == 0 ? null : name)));
        var address = new List<(string, string)>();
        foreach (var name in Urls(spec).SelectMany(RecordSearch.UrlFields).Distinct(StringComparer.Ordinal)) address.Add((name, await ShownAsync(name)));
        return new Columns(label, subs, searched, address, spec.Typed?.Mark is { } mark ? RecordOrderBy.Value(type, mark.When, hidden) : null);
    }

    private static IReadOnlyList<string> Urls(RecordSearchSpec spec) => spec.Typed is { Urls.Count: > 0 } typed ? typed.Urls : spec.Url.Length == 0 ? []
        : [spec.Url];

    /// <summary>The condition of the text: one of the searched columns holds it, or a code holds it without its separators.</summary>
    private static void Matches(RecordFilter filter, RecordSearchSpec spec, Columns columns, string term)
    {
        var like = filter.Param(RecordSql.Like(term, true, true));
        var tests = columns.Searched.Select(c => $"{c.Sql} LIKE {like} ESCAPE '\\'").ToList();
        if (Bare(term) is { Length: >= 3 } bare && columns.Searched.Where(c => IsCode(spec, c.Field)).ToList() is { Count: > 0 } codes)
        {
            var code = filter.Param(RecordSql.Like(bare, true, true));
            tests.AddRange(codes.Select(c => $"{RecordSearchWords.Bare(c.Sql)} LIKE {code} ESCAPE '\\'"));
        }
        filter.Add("(" + string.Join(" OR ", tests) + ")");
    }

    private static bool IsCode(RecordSearchSpec spec, string field) => spec.Typed?.Codes.Contains(field) == true;
    private static string Bare(string text) => string.Concat(RecordSearchWords.Split(text));

    /// <summary>The rows the reader may find (every active row under the fixed filter for an open picker), narrowed by <paramref name="narrow"/>.</summary>
    private async Task<List<Dictionary<string, object?>>> ReadAsync(RecordType type, RecordSearchSpec spec, Columns columns, bool open, int? projectId,
        Action<RecordFilter>? narrow, CancellationToken ct)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        await RecordFindable.NarrowAsync(services, filter, type, Finder, open, ct);
        narrow?.Invoke(filter);
        // the project of the search narrows the rows by the field the search names; without one the project is not used
        if (projectId.HasValue && spec.Project is { } project && RecordFields.Of(type, project) is not null)
            filter.Add($"{RecordSql.Column(type, project)} = {filter.Param(projectId.Value)}");

        var id = RecordSql.Sys(type, "id");
        var select = new List<(string Name, string Sql)> { ("id", id), ("label", columns.Label) };
        select.AddRange(columns.Subs.Select((c, i) => ("sub" + i.ToString(CultureInfo.InvariantCulture), c.Sql)));
        select.AddRange(columns.Searched.Select((c, i) => ("text" + i.ToString(CultureInfo.InvariantCulture), c.Sql)));
        select.AddRange(columns.Address.Select((c, i) => ("url" + i.ToString(CultureInfo.InvariantCulture), c.Sql)));
        if (columns.Mark is { } mark) select.Add((Mark, mark));
        var order = spec.Typed is not { } typed ? [] : typed.Order.Count > 0
            ? typed.Order.Select(f => RecordSql.Column(type, f.TrimStart('-')) + (f.StartsWith('-') ? " DESC" : " ASC")).ToList()
            : columns.Label == "NULL" ? [] : new List<string> { columns.Label + " ASC" };
        order.Add(id + " DESC");
        var top = spec.Typed is null ? RecordSearch.MaxRowsPerType : MaxTypedRows;
        var sql = $"SELECT TOP ({top}) {string.Join(", ", select.Select(c => c.Sql))} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY "
            + $"{string.Join(", ", order)};";
        return await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), sql, parameters, select.Select(c => c.Name).ToList(), ct);
    }

    /// <summary>The titles sub-label values show: of a choice and a status, and the <c>texts</c> of a typed search.</summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>?> TitlesAsync(RecordType type, RecordSearchSpec spec,
        CancellationToken ct)
    {
        if (spec.SubLabels is null) return null;
        var titles = (await RecordSearch.SubLabelTitlesAsync(services, type, spec.SubLabels, CultureInfo.CurrentUICulture.Name, ct))
            .ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);
        foreach (var (field, texts) in spec.Typed?.TextsIn(Language) ?? new Dictionary<string, IReadOnlyDictionary<string, object?>>()) titles[field] = texts;
        return titles;
    }

    /// <summary>The hit of a row; null when a row read as a near match is not near.</summary>
    private GlobalSearchResultItemDto? Hit(RecordSearchSpec spec, Columns columns, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? titles,
        string term, Dictionary<string, object?> row, HashSet<int> matched, HashSet<int> meant)
    {
        string Text(string name, int i) => EntityJson.Show(row[name + i.ToString(CultureInfo.InvariantCulture)]);
        var id = RecordDb.IdOf(row);
        var label = EntityJson.Show(row["label"]);
        var sub = titles is null ? Text("sub", 0)
            : RecordSearch.SubLabelText(columns.Subs.Select(s => s.Field).ToList(),
            columns.Subs.Select((s, i) => Short(spec, row["sub" + i.ToString(CultureInfo.InvariantCulture)])).ToList(), titles);
        var mark = columns.Mark is not null && Convert.ToInt32(row[Mark], CultureInfo.InvariantCulture) == 1
            ? AccessSteps.Text(spec.Typed!.Mark!.Value.Text)?.Resolve(CultureInfo.CurrentUICulture) : null;
        // with weights the score counts where the text was found, else the label and the sub-label do
        var score = spec.Weights is null && spec.Typed is null ? SearchScoring.ComputeWeightedScore(term, (label, 1.0), (sub, 0.6))
            : SearchScoring.ComputeWeightedScore(term, columns.Searched.Select((c, i) => ((string?)Text("text", i), c.Weight)).ToArray());
        if (Bare(term) is { Length: >= 3 } bare)
            for (var i = 0; i < columns.Searched.Count; i++)
                if (IsCode(spec, columns.Searched[i].Field))
                    score = Math.Max(score, (int)Math.Round(SearchScoring.ComputeFieldScore(Bare(Text("text", i)), bare) * 0.9));
        if (meant.Contains(id)) score = Math.Max(score, SearchScoring.ScoreFuzzy);
        if (matched.Contains(id)) score = Math.Max(score, 1);   // found in a searched field that is not the label
        if (score <= 0) return null;

        var values = columns.Address.Select((c, i) => (c.Field, Value: Text("url", i))).ToDictionary(v => v.Field, v => v.Value, StringComparer.Ordinal);
        // a typed search has a group of its own, which shows its title
        var group = spec.Typed is null ? spec.Title?.Resolve(CultureInfo.CurrentUICulture) : null;
        return new GlobalSearchResultItemDto
        {
            EntityType = spec.Typed?.Type ?? EntityType,
            Id = id,
            Label = label,
            HighlightedLabel = SearchScoring.Highlight(label, term),
            SubLabel = string.Join(" · ", new[] { group, sub, mark }.Where(s => !string.IsNullOrWhiteSpace(s))),
            Url = RecordSearchTyped.AddressOf(Urls(spec), id, values),
            Icon = spec.Icon,
            Score = score,
        };
    }

    /// <summary>A long text of the second line of a typed search is cut (a summary, a message).</summary>
    private static object? Short(RecordSearchSpec spec, object? value) => spec.Typed is not null && value is string { Length: > MaxSubLabel } text
        ? text[..MaxSubLabel] + "..." : value;

    /// <summary>The rows the knowledge base finds near in meaning; none when it is not reachable. One question per text and request, however many types
    /// ask.</summary>
    private async Task<HashSet<int>> MeantAsync(string source, string term)
    {
        if (services.GetService<IKnowledgeBaseService>() is not { } knowledge) return [];
        try
        {
            if (_meant is not { } asked || asked.Term != term)
                _meant = asked = (term, knowledge.SearchAsync(new KnowledgeBaseQuestion(term, MaxMeant, Finder.Roles, Finder.UserName) { Least = Alike },
                    Aborted));
            return (await asked.Found).Where(r => r.SourceType == source).Select(r => r.SourceId).ToHashSet();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            services.GetService<ILogger<RecordSearchProvider>>()?.LogWarning(ex, "The knowledge base did not answer a search of {Source}.", source);
            return [];
        }
    }
}
