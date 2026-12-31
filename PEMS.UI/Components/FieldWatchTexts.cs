using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>The library texts of a field suggestion (<see cref="FieldSuggest"/>) that names none, and of a suggestion or check that got no answer.</summary>
public static class FieldWatchTexts
{
    public static TranslatableText Ambiguous => DefaultTexts.Text("ui.fieldWatch.ambiguous");
    public static TranslatableText Failed => DefaultTexts.Text("ui.fieldWatch.failed");
}
