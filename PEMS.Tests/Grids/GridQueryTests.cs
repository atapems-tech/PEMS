using PEMS.Application.Grids;

namespace PEMS.Tests.Grids;

/// <summary>SCRUM-54: the request of the data grid is read safely: clamped sizes, sorts, and filters with their operators.</summary>
public sealed class GridQueryTests
{
    private static GridRequest Req(string query, int pageSize = 50)
        => GridRequest.FromQuery(query.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Select(a => new KeyValuePair<string, string?>(a[0], Uri.UnescapeDataString(a.Length > 1 ? a[1] : ""))), pageSize);

    [Fact]
    public void The_request_is_read_with_clamped_sizes_sorts_and_filters()
    {
        var r = Req("page=0&pageSize=99999&sort=name,-created,%2Bage&q=%20pump%20&f.name=abc&f.age=gte:18&f.status=in:Open,Closed&f.bad=unknown:1");
        Assert.Equal((1, GridRequest.MaxPageSize), (r.Page, r.PageSize));
        Assert.Equal(new[] { "name", "created", "age" }, r.Sort.Select(s => s.Field));
        Assert.Equal(new[] { false, true, false }, r.Sort.Select(s => s.Descending));
        Assert.Equal("pump", r.Search);
        Assert.Contains(new GridFilter("name", "", "abc"), r.Filters);
        Assert.Contains(new GridFilter("age", "gte", "18"), r.Filters);
        Assert.Contains(new GridFilter("status", "in", "Open,Closed"), r.Filters);
        Assert.Contains(new GridFilter("bad", "", "unknown:1"), r.Filters);   // not an operator: a plain value
    }

    [Fact]
    public void An_optional_filter_is_eq_when_given()
    {
        Assert.Contains(new GridFilter("age", "eq", "18"), Req("f.age=opt:18").Filters);   // SCRUM-1177: read as a plain eq
    }

    [Fact]
    public void An_optional_filter_is_no_filter_when_blank()
    {
        Assert.Empty(Req("f.age=opt:&f.name=opt:%20").Filters);
    }

    /// <summary>SCRUM-1133: a page link sends a filter of any operator with a parameter that may be blank.</summary>
    [Theory]
    [InlineData("opt-gt:2", "gt", "2")]
    [InlineData("opt-contains: Hall ", "contains", "Hall")]
    [InlineData("opt-gt:", null, null)]
    [InlineData("opt-other:2", "", "opt-other:2")]
    public void An_optional_operator_filters_when_a_value_is_given_and_not_when_it_is_blank(string text, string? op, string? value)
    {
        var filters = GridRequest.FromQuery([new("f.revisions", text)]).Filters;

        if (op is null) Assert.Empty(filters);
        else Assert.Equal(new GridFilter("revisions", op, value), Assert.Single(filters));
    }
}
