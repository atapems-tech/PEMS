using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>The library texts of an item-rows field (<see cref="FieldItemRows"/>) that names none.</summary>
public static class ItemRowsTexts
{
    public static TranslatableText Add => DefaultTexts.Text("ui.itemRows.add");
    public static TranslatableText Remove => DefaultTexts.Text("ui.itemRows.remove");
    public static TranslatableText Up => DefaultTexts.Text("ui.itemRows.up");
    public static TranslatableText Down => DefaultTexts.Text("ui.itemRows.down");
    public static TranslatableText NotCatalogued => DefaultTexts.Text("ui.itemRows.notCatalogued");
}
