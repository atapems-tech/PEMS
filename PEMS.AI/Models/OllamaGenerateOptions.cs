namespace PEMS.AI.Models;

public class OllamaGenerateOptions
{
    public string? Model { get; set; }
    public bool JsonMode { get; set; } = false;
    public double Temperature { get; set; } = 0.1;

    // the longest answer; without it there is no limit
    public int? MaxResponseTokens { get; set; }
}
