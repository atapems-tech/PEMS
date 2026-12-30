namespace PEMS.Application.DTOs;

/// <summary>One search result, the same shape for every kind of record.</summary>
public class GlobalSearchResultItemDto
{
    public string EntityType { get; set; } = "";
    public int Id { get; set; }

    // the text shown (such as a tag number), with <mark> around the part that matched
    public string HighlightedLabel { get; set; } = "";

    // the same text without marks, for the input after the user chose the result
    public string Label { get; set; } = "";

    // a helping line below the label (such as "Pump - Unit 100 - Mechanical")
    public string? SubLabel { get; set; }

    // the address of the detail page, when the search is used to go there
    public string? Url { get; set; }

    // how well it matched, for sorting (Exact > StartsWith > Contains > Fuzzy)
    public int Score { get; set; }

    // the icon of a hit when its model declares one (search.icon); null = the icon of the group
    public string? Icon { get; set; }
}

public class GlobalSearchResponseDto
{
    public string EntityType { get; set; } = "";
    public string Query { get; set; } = "";
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int TotalCount { get; set; }
    public bool HasMore { get; set; }
    public List<GlobalSearchResultItemDto> Items { get; set; } = new();
}

public class SearchEntityTypeDto
{
    public string EntityType { get; set; } = "";
    public string DisplayName { get; set; } = "";
}

/// <summary>One entity type's results in a search over every provider the user may open.</summary>
public class GlobalSearchGroupDto
{
    public string EntityType { get; set; } = "";

    /// <summary>The title and icon the definition of the type gives; null: the text of the type, the common icon.</summary>
    public string? Title { get; set; }
    public string? Icon { get; set; }
    public int TotalCount { get; set; }
    public List<GlobalSearchResultItemDto> Items { get; set; } = new();
}
