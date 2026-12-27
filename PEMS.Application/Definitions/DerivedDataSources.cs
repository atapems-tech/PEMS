namespace PEMS.Application.Definitions;

/// <summary>The names of the choice lists that old record types had: <c>{recordType}-options</c>. A converted model answers to them
/// (<see cref="ConvertedKeys"/>).</summary>
public static class DerivedDataSources
{
    public const string Kind = "data-source";
    public const string RecordTypeKind = "record-type";
    public const string OptionsSuffix = "-options";

    /// <summary>The record type a derived key names, or null when the key does not follow the pattern.</summary>
    public static string? RecordTypeOf(string kind, string key)
        => kind == Kind && key.Length > OptionsSuffix.Length && key.EndsWith(OptionsSuffix, StringComparison.Ordinal) ? key[..^OptionsSuffix.Length] : null;
}
