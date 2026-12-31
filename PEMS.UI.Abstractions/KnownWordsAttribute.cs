namespace PEMS.UI.Abstractions;

/// <summary>The words a text option knows, a blank between them. The manifest of the component lists them, so the editor offers them and the check refuses
/// another word; a stored page with another word is still drawn.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class KnownWordsAttribute(string words) : Attribute
{
    /// <summary>The colours of a button.</summary>
    public const string ButtonTones = "primary secondary neutral success danger warning info light dark";
    /// <summary>The colours of a mark in a view.</summary>
    public const string MarkTones = "primary secondary neutral accent success danger warning info";

    public IReadOnlyList<string> Words { get; } = words.Split(' ');
}
