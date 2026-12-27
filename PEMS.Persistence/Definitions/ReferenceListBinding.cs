namespace PEMS.Persistence.Definitions;

/// <summary>
/// Where a list lives: the lookup entity, the property that holds the stable row key, the active flag (retire) and what a new row gets besides its values.
/// SCRUM-1147: a table with no key column gives <paramref name="MatchBy"/> instead of a key property: the values (one or more, such as Name and LetterType)
/// that find a row's table row, compared without case. The stable key then lives only in ReferenceDataRowStates. Such a list only adds: a row whose table
/// row is gone or no longer matches (the customer deleted it or edited its natural key) is not brought back once the product wrote or adopted it, and a row
/// the product stops shipping is left as it is.
/// </summary>
/// <remarks>SCRUM-1192: <paramref name="Lookups"/> lets a value name a row of another table by its code (<c>"disciplineId": "MECH"</c>); it is written as
/// that row's key.</remarks>
public sealed record ReferenceListBinding<T>(string ListKey, string? KeyProperty, string? ActiveProperty = null, Action<T>? OnCreate = null,
    IReadOnlyList<string>? MatchBy = null,
    IReadOnlyList<ReferenceLookup>? Lookups = null) where T : class, new()
{
    /// <summary>SCRUM-1348: a missing row is added; a stored one is never compared, changed, retired or remembered.</summary>
    public bool AddOnly { get; init; }

    /// <summary>SCRUM-1348: with <see cref="AddOnly"/>, a row is added only while the table had no row with its value of this property.</summary>
    public string? WhenNone { get; init; }

    /// <summary>SCRUM-766: with <see cref="AddOnly"/>, rows are added only while the table has no row at all.</summary>
    public bool OnlyEmpty { get; init; }

    /// <summary>SCRUM-766: with <see cref="AddOnly"/>, the properties a stored row gets from the list while they are empty (a parent in the same
    /// table).</summary>
    public IReadOnlyList<string> FillEmpty { get; init; } = [];

    /// <summary>SCRUM-766: with <see cref="AddOnly"/>, the property with the name of a row and the one with its other codes: a row whose key or name a
    /// stored row already goes by is there already.</summary>
    public string? Name { get; init; }

    /// <inheritdoc cref="Name"/>
    public string? Aliases { get; init; }

    /// <summary>SCRUM-1348: the collections the links of a new row fill, by the codes of their targets (an unknown code is left out).</summary>
    public IReadOnlyList<ReferenceLookup> Links { get; init; } = [];
}

/// <summary>
/// SCRUM-1192: the value <paramref name="Value"/> of a list holds the <paramref name="CodeProperty"/> of a row of <paramref name="Entity"/> (compared
/// without case) and is written as its <paramref name="KeyProperty"/>. A row whose code resolves to nothing is skipped and reported
/// (<see cref="ReferenceDataApplyResult.Unresolved"/>): never written with a null key, never retired.
/// </summary>
public sealed record ReferenceLookup(string Value, Type Entity, string CodeProperty, string KeyProperty)
{
    /// <summary>SCRUM-1348: a property with more codes of the row, separated by commas; a row's own code goes first.</summary>
    public string? Aliases { get; init; }

    /// <summary>SCRUM-1348: active rows only.</summary>
    public bool Active { get; init; }

    /// <summary>SCRUM-1348: a code that resolves to nothing is written as nothing instead of leaving the row out.</summary>
    public bool Optional { get; init; }
}
