namespace PEMS.UI.Abstractions;

/// <summary>
/// SCRUM-1247 (Robust Flexible DEC, option C of the 2026-12-09 definitions report): the standard texts the engines give a place whose meaning they know, so a definition
/// does not repeat them. A text written in the definition always wins; these are used only when it is left out. The validation messages have their own home
/// (ValidationMessages in PEMS.Web, by constraint code). Every text here is in both languages; changing one changes every screen that relies on it.
/// </summary>
public static class DefaultTexts
{
    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>The main submit button of a form (<see cref="FormDefinition.SubmitLabel"/>).</summary>
    public static TranslatableText Save { get; } = T("Save", "ذخیره");

    /// <summary>The header of a grid column of type <c>actions</c>.</summary>
    public static TranslatableText ActionsColumn { get; } = T("Actions", "عملیات");

    /// <summary>Grid column headers by column key (the field the column shows).</summary>
    private static readonly IReadOnlyDictionary<string, TranslatableText> Columns = new Dictionary<string, TranslatableText>(StringComparer.Ordinal)
    {
        ["status"] = T("Status", "وضعیت"),
        ["code"] = T("Code", "کد"),
        ["isActive"] = T("Active", "فعال"),
        ["title"] = T("Title", "عنوان"),
        ["name"] = T("Name", "نام"),
        ["description"] = T("Description", "توضیحات"),
        ["priority"] = T("Priority", "اولویت"),
        ["unit"] = T("Unit", "واحد"),
        ["titleFa"] = T("Title (Persian)", "عنوان (فارسی)"),
        ["titleEn"] = T("Title (English)", "عنوان (انگلیسی)"),
        ["discipline"] = T("Discipline", "دیسیپلین"),
        ["reason"] = T("Reason", "دلیل"),
        ["count"] = T("Count", "تعداد"),
        ["key"] = T("Key", "کلید"),
        ["tagNumber"] = T("Tag", "تگ"),
        ["number"] = T("Number", "شماره"),
        ["type"] = T("Type", "نوع"),
        ["note"] = T("Note", "توضیح"),
        ["order"] = T("Order", "ترتیب"),
        ["sortOrder"] = T("Order", "ترتیب"),
        ["date"] = T("Date", "تاریخ"),
        ["project"] = T("Project", "پروژه"),
        ["equipment"] = T("Equipment", "تجهیز"),
        ["vendor"] = T("Vendor", "فروشنده"),
    };

    /// <summary>Grid row action labels by action key.</summary>
    private static readonly IReadOnlyDictionary<string, TranslatableText> RowActions = new Dictionary<string, TranslatableText>(StringComparer.Ordinal)
    {
        ["edit"] = T("Edit", "ویرایش"),
        ["toggle"] = T("Activate / deactivate", "فعال / غیرفعال"),
        ["open"] = T("Open", "باز کردن"),
        ["delete"] = T("Delete", "حذف"),
        ["remove"] = T("Remove", "حذف"),
        ["details"] = T("Details", "جزئیات"),
        ["reject"] = T("Reject", "رد"),
        ["approve"] = T("Approve", "تأیید"),
        ["review"] = T("Review", "بازبینی"),
        ["deactivate"] = T("Deactivate", "غیرفعال‌سازی"),
        ["up"] = T("Up", "بالا"),
        ["down"] = T("Down", "پایین"),
    };

    /// <summary>The header of a grid column left out of its definition: <c>actions</c> columns, then the column key; null when there is no standard text.</summary>
    public static TranslatableText? ColumnHeader(string? key, string? type)
        => type == "actions" ? ActionsColumn : key is not null && Columns.TryGetValue(key, out var t) ? t : null;

    /// <summary>The label of a grid row action left out of its definition, by action key; null when there is no standard text.</summary>
    public static TranslatableText? RowActionLabel(string? key) => key is not null && RowActions.TryGetValue(key, out var t) ? t : null;

    /// <summary>The last resort when a definition leaves out a text that has no standard: the key itself in both languages (the definition stays valid; the editor shows it).</summary>
    public static TranslatableText Fallback(string? key) => TranslatableText.Literal(key);
}
