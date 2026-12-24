using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using ZXing;
using ZXing.Common;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1374: draws a text as a machine-readable symbol (a linear barcode or a QR code), on this server only: no text leaves it. It serves the picture source <c>code-image</c>
/// (<see cref="CodeImageProvider"/>) and the block <c>code</c> of a PDF layout (<see cref="PdfLayoutRenderer"/>).
/// </summary>
public static class CodeSymbols
{
    public const string Default = "Code128";
    private static readonly IReadOnlyDictionary<string, (BarcodeFormat Format, bool Square)> Kinds = new Dictionary<string, (BarcodeFormat, bool)>(StringComparer.OrdinalIgnoreCase)
    {
        [Default] = (BarcodeFormat.CODE_128, false), ["Code39"] = (BarcodeFormat.CODE_39, false), ["QR"] = (BarcodeFormat.QR_CODE, true),
    };

    // the licence is also set by Program.cs; a test draws without it
    static CodeSymbols() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>The symbologies a definition may name.</summary>
    public static IEnumerable<string> Names => Kinds.Keys;
    public static bool IsKnown(string? symbology) => symbology is not null && Kinds.ContainsKey(symbology);

    // an empty or unknown symbology of a stored row is drawn as the default one
    private static (BarcodeFormat Format, bool Square) Of(string? symbology) => Kinds.GetValueOrDefault(symbology ?? "", Kinds[Default]);

    public static string Svg(string text, string? symbology)
    {
        var (format, square) = Of(symbology);
        return new BarcodeWriterSvg { Format = format, Options = new EncodingOptions { Margin = 2, Width = square ? 240 : 360, Height = square ? 240 : 90 } }.Write(text).Content;
    }

    public static byte[] Png(string text, string? symbology, int width = 400)
        => new Drawing(Svg(text, symbology), width, Of(symbology).Square ? width : width / 4).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 300 }).First();

    /// <summary>One page that holds nothing but the symbol.</summary>
    private sealed class Drawing(string svg, int width, int height) : IDocument
    {
        public void Compose(IDocumentContainer container) => container.Page(page =>
        {
            page.Size(width, height, Unit.Point);
            page.Margin(0);
            page.Content().Svg(svg).FitArea();
        });
    }
}

/// <summary>
/// SCRUM-1374: a stored text as a picture of its symbol, answered by <c>GET /x/{key}</c>:
/// <c>{ "kind": "provider", "provider": "code-image", "parameters": { "source": "tool-tags", "args": { "id": "param:id" }, "code": "tag", "symbology": "kind", "format": "svg" } }</c>.
/// The text is the column <c>code</c> of the first row of the grid source, its symbology the column <c>symbology</c> (<see cref="CodeSymbols.Default"/> when left out); <c>format</c> is svg
/// (when left out) or png. The source is read as the signed-in user, with its own permission, gate and row access; no row is a 404, a refused source a 403.
/// </summary>
public sealed class CodeImageProvider : IDataSourceProvider
{
    public const string ProviderKey = "code-image";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:code-image");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>It has no choices; it is read through <c>GET /x/{key}</c>.</summary>
    public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var p = parameters ?? [];
        var errors = Properties.Unknown(p).Select(name => new DefinitionFieldError("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of code-image.")).ToList();
        errors.AddRange(new RowsJsonProvider().ValidateParameters(Rows(p)));   // source and args
        if (!RecordSql.IsName(EntityJson.Str(p["code"]))) errors.Add(new("/code", "required", "Def_Err_Required", "code is the column that holds the text to draw."));
        if (p["symbology"] is { } symbology && !RecordSql.IsName(EntityJson.Str(symbology))) errors.Add(new("/symbology", "wrong-type", "Def_Err_Type", $"symbology is the column that holds one of: {string.Join(", ", CodeSymbols.Names)}."));
        if (p["format"] is { } format && EntityJson.Str(format) is not ("svg" or "png")) errors.Add(new("/format", "wrong-value", "Def_Err_Type", "format is svg or png."));
        return errors;
    }

    /// <summary>The read of the one row, as the source <c>rows-json</c> reads it.</summary>
    private static JsonObject Rows(JsonObject p)
    {
        var rows = new JsonObject { ["source"] = p["source"]?.DeepClone(), ["first"] = true };
        if (p["args"] is { } args) rows["args"] = args.DeepClone();
        return rows;
    }

    /// <summary>The picture of a row; null when it has no text. Pure.</summary>
    public static (byte[] Bytes, string ContentType, string FileName)? Picture(JsonObject parameters, IReadOnlyDictionary<string, object?> row)
    {
        string? Value(string name) => EntityJson.Str(parameters[name]) is { } column ? row.GetValueOrDefault(column)?.ToString() : null;
        if (Value("code") is not { Length: > 0 } code) return null;
        return EntityJson.Str(parameters["format"]) == "png"
            ? (CodeSymbols.Png(code, Value("symbology")), "image/png", code + ".png")
            : (System.Text.Encoding.UTF8.GetBytes(CodeSymbols.Svg(code, Value("symbology"))), "image/svg+xml", code + ".svg");
    }

    public static async Task<((byte[] Bytes, string ContentType, string FileName)? File, bool Refused)> ReadAsync(IServiceProvider services, JsonObject parameters, DataSourceRequest request, CancellationToken ct)
    {
        var (row, refused) = await RowsJsonProvider.ReadAsync(services, Rows(parameters), request, ct);
        return (row is IReadOnlyDictionary<string, object?> found ? Picture(parameters, found) : null, refused);
    }
}
