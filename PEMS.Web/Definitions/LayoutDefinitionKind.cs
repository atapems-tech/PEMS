using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// A layout is the frame of a page, defined as data (ADR-0011 point 3): a tree of containers with named regions in it. A page names its layout and fills
/// the regions with component instances; the page host writes the containers around them. Only plain containers are allowed (no script, no inline style, no
/// event handlers). <code>{ "root": { "tag": "div", "css": "lp-page", "children": [ { "region": "header" }, { "tag": "section", "children": [ { "region":
/// "content", "required": true } ] } ] } }</code>
/// </summary>
public sealed class LayoutDefinitionKind : IDefinitionKind
{
    private const int MaxDepth = 8;
    private static readonly HashSet<string> Tags = new(StringComparer.Ordinal) { "div", "section", "header", "main", "aside", "footer", "nav", "article" };
    private static readonly CatalogInputs NodeProperties = CatalogInputs.Of("layout.node");
    private static readonly CatalogInputs RegionProperties = CatalogInputs.Of("layout.region");
    private static readonly Regex RegionName = new("^[a-z][a-z0-9-]{0,39}$", RegexOptions.Compiled);
    private static readonly Regex CssClasses = new(@"^[A-Za-z0-9_\- ]{0,200}$", RegexOptions.Compiled);

    public string Key => "layout";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        var root = JsonNode.Parse(payloadJson) as JsonObject;
        if (root is null) return [new("", "invalid-layout", "Def_Err_Layout", "A layout is an object.")];
        errors.ExpectOnly(root, CatalogInputs.Of("layout"), "", "a property of a layout");
        if (root["root"] is not JsonObject tree) { errors.Required("/root", "A layout needs a root container."); return errors; }
        var regions = new HashSet<string>(StringComparer.Ordinal);
        Walk(tree, "/root", 1, regions, errors);
        if (regions.Count == 0) errors.Add(new("/root", "no-region", "Def_Err_LayoutRegion", "A layout needs at least one region."));
        return errors;
    }

    private static void Walk(JsonObject node, string at, int depth, HashSet<string> regions, List<DefinitionFieldError> errors)
    {
        if (depth > MaxDepth) { errors.Add(new(at, "too-deep", "Def_Err_Depth", $"A layout is at most {MaxDepth} containers deep.")); return; }

        if (node.ContainsKey("region"))
        {
            errors.ExpectOnly(node, RegionProperties, at, "a property of a region");
            var name = Str(node["region"]);
            if (name is null || !RegionName.IsMatch(name))
                errors.Add(new(at + "/region", "invalid-name", "Def_Err_RegionName", "A region name is lower-case letters, digits and hyphens."));
            else if (!regions.Add(name)) errors.Duplicate(at + "/region", $"The region \"{name}\" is used twice.");
            errors.Expect(node["required"], IsYesNo, at + "/required", "required is true or false.");
            return;
        }

        errors.ExpectOnly(node, NodeProperties, at, "a property of a container");
        var tag = Str(node["tag"]) ?? "div";
        if (!Tags.Contains(tag))
            errors.Add(new(at + "/tag", "invalid-tag", "Def_Err_LayoutTag",
                $"\"{tag}\" is not an allowed container (div, section, header, main, aside, footer, nav, article)."));
        if (node["css"] is { } css && (Str(css) is not { } classes || !CssClasses.IsMatch(classes)))
            errors.Add(new(at + "/css", "invalid-css", "Def_Err_LayoutCss", "css is a list of class names."));
        if (node["children"] is not JsonArray children) { errors.Required(at + "/children", "A container needs children."); return; }
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is JsonObject child) Walk(child, $"{at}/children/{i}", depth + 1, regions, errors);
            else errors.WrongType($"{at}/children/{i}", "A child is a container or a region.");
        }
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
