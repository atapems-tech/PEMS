using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class NumberingSequence : BaseEntity
{
    public int NumberingSequenceId { get; set; }

    public string DocumentType { get; set; } = string.Empty;

    public string ScopeKey { get; set; } = string.Empty;

    public int CurrentValue { get; set; }

    public string Prefix { get; set; } = string.Empty;

    public int PadWidth { get; set; } = 4;

    public bool IncludeScopeInFormat { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
