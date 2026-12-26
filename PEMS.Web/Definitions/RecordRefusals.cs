using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The two answers every record step gives in the same words: its definition is not complete, and the caller has no right to it.</summary>
internal static class RecordRefusals
{
    public static readonly TranslatableText NotSetUpText = Msg("The action is not set up.", "کنش درست تنظیم نشده است.");

    public static ActionOutcome NotSetUp() => ActionOutcome.Refused(NotSetUpText);

    public static ActionOutcome NotAllowed() => ActionOutcome.Refused(RecordGates.Forbidden);
}
