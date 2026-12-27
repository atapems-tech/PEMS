using PEMS.AI.Interfaces;
using PEMS.AI.Services;
using PEMS.Application.AI.OCR;
using PEMS.Application.AI.Parser;

namespace PEMS.Web.Configuration;

/// <summary>Reading the text of a file, and the language model on the customer's own server.</summary>
public static class StartAi
{
    public static void AddPemsAi(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<OcrOptions>(configuration.GetSection("OCR"));
        services.AddScoped<IOcrService, TesseractOcrService>();

        services.AddScoped<ITextExtractor, PdfTextExtractor>();
        services.AddScoped<ITextExtractor, WordTextExtractor>();
        services.AddScoped<ITextExtractor, ExcelTextExtractor>();
        services.AddScoped<ITextExtractor, ImageTextExtractor>();
        services.AddScoped<IDocumentTextExtractorFactory, DocumentTextExtractorFactory>();

        var url = configuration.Required("Ollama:Url");
        if (!url.EndsWith('/')) url += "/";
        var timeoutMinutes = configuration.RequiredDouble("Ollama:TimeoutMinutes");
        services.AddHttpClient<IOllamaService, OllamaService>(client =>
        {
            client.BaseAddress = new Uri(url);
            client.Timeout = TimeSpan.FromMinutes(timeoutMinutes);
        });
    }
}
