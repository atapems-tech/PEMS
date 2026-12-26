using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1417: a condition or a value of a definition that cannot be worked out (a text compared with a number, a division by zero) is a fault of the definition, never the answer "no": it is logged with its place,
/// and what depends on it is refused, so the transaction is undone and the user reads why. A run no user waits for (a reminder, the rules of other people) logs it and goes on with the others.
/// </summary>
public static class BrokenConditions
{
    public static readonly TranslatableText Text = TranslatableText.Of(
        ("en", "A condition or a value of this step could not be worked out, so nothing was saved. Tell the administrator."),
        ("fa", "یکی از شرط‌ها یا مقدارهای این گام قابل محاسبه نبود و چیزی ذخیره نشد. به مدیر سیستم اطلاع دهید."));

    /// <summary>Logs the broken expression of <paramref name="place"/> for the record <paramref name="record"/>.</summary>
    public static void Log(IServiceProvider services, ExpressionException fault, string place, object? record)
        => services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.BrokenConditions")
            .LogError(fault, "The expression {Expression} of {Place} could not be worked out for the record {Record}.", fault.Expression, place, record);

    public static ActionOutcome Refused(IServiceProvider services, ExpressionException fault, string place, object? record)
    {
        Log(services, fault, place, record);
        return ActionOutcome.Refused(Text);
    }
}
