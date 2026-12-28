using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>A condition or a value of a definition that cannot be worked out (a text compared with a number, a division by zero) is a fault of the definition,
/// never the answer "no".</summary>
public static class BrokenConditions
{
    public static TranslatableText Text => EngineText("broken.conditionOrValueStepCould");

    public static void Log(IServiceProvider services, ExpressionException fault, string place, object? record)
        => services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.BrokenConditions")
            .LogError(fault, "The expression {Expression} of {Place} could not be worked out for the record {Record}.", fault.Expression, place, record);

    public static ActionOutcome Refused(IServiceProvider services, ExpressionException fault, string place, object? record)
    {
        Log(services, fault, place, record);
        return ActionOutcome.Refused(Text);
    }
}
