using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class DefinitionGrantSummary
{
    [Key, MaxLength(161)]
    public string GrantKey { get; set; } = string.Empty;

    [MaxLength(40)]
    public string Kind { get; set; } = string.Empty;

    [MaxLength(120)]
    public string DefinitionKey { get; set; } = string.Empty;

    public int AllowCount { get; set; }

    public int DenyCount { get; set; }

    public int RoleCount { get; set; }
}
