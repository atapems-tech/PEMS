namespace PEMS.UI.Abstractions;

/// <summary>Cleans stored markup before it is shown: no script, no foreign class, no address outside the allowed ones. The host gives it. Without it a
/// component shows the markup as text.</summary>
public interface IStoredMarkup
{
    string Clean(string html);
}
