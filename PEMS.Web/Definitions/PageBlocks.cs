using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

// SCRUM-1385: one list of blocks where each block stands for itself: a link is shown to who may open it, a line only when the record has it.
//   "blocks": [ { "type": "link", "href": "/f/order-close?id={{params.id}}", "text": { ... }, "permission": "Order.Close", "showWhen": "record.isOpen == true" }, ... ]
// permission is Module.Action and is asked as on an instance of a page; showWhen is an expression over what a page offers and the bound record (a record that is not there has no values).
// A block that is left out is not sent to the reader. A part without a block left is not drawn.
public static class PageBlocks
{
    private const string Blocks = "blocks", ShowWhen = "showWhen", Permission = "permission";

    private static string? Text(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String && (string?)v is { Length: > 0 } text ? text : null;

    /// <summary>Takes the blocks the reader does not see out of <paramref name="options"/>; false when none is left.</summary>
    public static async Task<bool> KeepShownAsync(JsonObject options, ExpressionContext context, Func<string, string?, Task<bool>> granted)
    {
        if (options[Blocks] is not JsonArray blocks || !blocks.OfType<JsonObject>().Any(b => b.ContainsKey(ShowWhen) || b.ContainsKey(Permission))) return true;
        foreach (var block in blocks.OfType<JsonObject>().ToList())
        {
            var shown = (Text(block[ShowWhen]) is not { } when || ExpressionCompiler.Compile(when, PageRenderer.RecordExpressionRoots).EvaluateCondition(context))
                && (Text(block[Permission]) is not { } permission || await granted(permission, Text(block["href"])));
            if (!shown) { blocks.Remove(block); continue; }
            block.Remove(ShowWhen);
            block.Remove(Permission);
        }
        return blocks.Count > 0;
    }

    /// <summary>The definition check of the two inputs.</summary>
    public static void Check(JsonNode? inputs, string at, List<DefinitionFieldError> errors)
    {
        if ((inputs as JsonObject)?[Blocks] is not JsonArray blocks) return;
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is not JsonObject block) continue;
            if (block[Permission] is { } permission && Text(permission) is null) errors.Add(new($"{at}/{i}/{Permission}", "wrong-type", "Def_Err_Type", "The permission of a block is Module.Action."));
            if (block[ShowWhen] is not { } when) continue;
            if (Text(when) is not { } expression) errors.Add(new($"{at}/{i}/{ShowWhen}", "wrong-type", "Def_Err_Type", "showWhen is an expression (text)."));
            else if (!ExpressionCompiler.TryCompile(expression, out _, out var error, PageRenderer.RecordExpressionRoots)) errors.Add(new($"{at}/{i}/{ShowWhen}", error!.Code, "Def_Err_Expression", error.Message));
        }
    }
}
