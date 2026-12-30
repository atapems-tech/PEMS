using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

// One list of blocks where each block stands for itself: a link is shown to who may open it, a line only when the record has it.
public static class PageBlocks
{
    private static readonly string[] Conditions = [ShowWhen, Permission, Step];

    private const string Blocks = "blocks", ShowWhen = "showWhen", Permission = "permission", Step = "step",
        DeniedReason = "deniedReason";

    /// <summary>Takes the blocks the reader does not see out of <paramref name="options"/>; false when none is left. A block with <c>step</c> stays while one
    /// of its steps is in <paramref name="openSteps"/>: open (null), or closed by a rule alone, then it is shown disabled with the reason.</summary>
    public static async Task<bool> KeepShownAsync(JsonObject options, ExpressionContext context, Func<string, string?, Task<bool>> granted,
        IReadOnlyDictionary<string, string?>? openSteps = null)
    {
        if (options[Blocks] is not JsonArray blocks || !blocks.OfType<JsonObject>().Any(b => Conditions.Any(b.ContainsKey))) return true;
        foreach (var block in blocks.OfType<JsonObject>().ToList())
        {
            var reasons = ModelFlows.Listed(Word(block[Step])).Where(s => openSteps?.ContainsKey(s) == true).Select(s => openSteps![s]).ToList();
            var shown = (Word(block[Step]) is null || reasons.Count > 0)
                && (Word(block[ShowWhen]) is not { } when
                    || ExpressionCompiler.Compile(when, PageRenderer.RecordExpressionRoots).EvaluateCondition(context))
                && (Word(block[Permission]) is not { } permission || await granted(permission, Word(block["href"])));
            if (!shown) { blocks.Remove(block); continue; }
            foreach (var condition in Conditions) block.Remove(condition);
            if (reasons.Count > 0 && !reasons.Contains(null)) block[DeniedReason] = reasons[0];
        }
        return blocks.Count > 0;
    }

    /// <summary>The check of the blocks of a part; <paramref name="readsSteps"/>: the part has the binding <c>openSteps</c>.</summary>
    public static void Check(JsonNode? inputs, string at, List<DefinitionFieldError> errors, bool readsSteps = false)
    {
        if ((inputs as JsonObject)?[Blocks] is not JsonArray blocks) return;
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is not JsonObject block) continue;
            if (block[Permission] is { } permission && Word(permission) is null)
                errors.WrongType($"{at}/{i}/{Permission}", "The permission of a block is Module.Action.");
            if (block[Step] is { } step && (!readsSteps || Word(step) is null))
                errors.WrongType($"{at}/{i}/{Step}", "step names a step of the workflow, or several with commas; the part reads the open ones by its binding openSteps.");
            if (block[ShowWhen] is not { } when) continue;
            if (Word(when) is not { } expression) errors.WrongType($"{at}/{i}/{ShowWhen}", "showWhen is an expression (text).");
            else errors.CheckExpression(expression, PageRenderer.RecordExpressionRoots, $"{at}/{i}/{ShowWhen}");
        }
    }
}
