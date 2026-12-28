namespace PEMS.UI.Abstractions;

/// <summary>The words of stored values the host knows in the language of the reader ("Safety", "Draft"). Optional: without it a value is shown as it is
/// stored.</summary>
public interface IStoredWords
{
    /// <summary>The word in the current language; null when the host does not know it.</summary>
    string? Of(string stored);
}
