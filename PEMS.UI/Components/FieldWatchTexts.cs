using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>SCRUM-947: the library texts of a field suggestion (<see cref="FieldSuggest"/>) that names none.</summary>
public static class FieldWatchTexts
{
    public static TranslatableText Ambiguous => DefaultTexts.Text("ui.fieldWatch.ambiguous");
}
