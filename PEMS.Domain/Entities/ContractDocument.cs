namespace PEMS.Domain.Entities;

public class ContractDocument : Document
{
    public int ContractId { get; set; }
    public Contract? Contract { get; set; }

    public string? ClauseReference { get; set; }
}
