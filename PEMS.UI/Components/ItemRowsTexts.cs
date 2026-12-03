using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>SCRUM-996: the library texts of an item-rows field (<see cref="FieldItemRows"/>) that names none.</summary>
public static class ItemRowsTexts
{
    public static TranslatableText Add { get; } = TranslatableText.Of(("en", "Add item"), ("fa", "افزودن قلم"));
    public static TranslatableText Remove { get; } = TranslatableText.Of(("en", "Remove"), ("fa", "حذف"));
    public static TranslatableText NotCatalogued { get; } = TranslatableText.Of(("en", "{0} (not catalogued)"), ("fa", "{0} (خارج از فهرست کالا)"));
}
