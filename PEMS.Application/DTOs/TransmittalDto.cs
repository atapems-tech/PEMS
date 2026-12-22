namespace PEMS.Application.DTOs;

/// <summary>ورودی یک گیرنده هنگام ساخت Transmittal - طبق بخش ۷ (Structured Recipients).</summary>
public class TransmittalRecipientInput
{
    public string Name { get; set; } = "";
    public string RecipientType { get; set; } = "External";
    public string? Organization { get; set; }
    public bool ResponseRequired { get; set; }
}
