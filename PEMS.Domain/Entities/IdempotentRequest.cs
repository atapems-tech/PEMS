using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

/// <summary>A create of the REST API that carried an <c>Idempotency-Key</c>, with its first answer; without a status it still runs.</summary>
public class IdempotentRequest
{
    public int IdempotentRequestId { get; set; }

    [MaxLength(256)]
    public string UserName { get; set; } = string.Empty;

    [MaxLength(200)]
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>The address and the body it came with, as one SHA-256 in hexadecimal.</summary>
    [MaxLength(64)]
    public string Fingerprint { get; set; } = string.Empty;

    public int? Status { get; set; }

    [MaxLength(400)]
    public string? Location { get; set; }

    [MaxLength(100)]
    public string? ETag { get; set; }

    public string? Body { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime ExpiresAtUtc { get; set; }
}
