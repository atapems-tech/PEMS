namespace PEMS.Application.Interfaces;

public sealed record LetterPdfRow(string CompanyName, string? Address, string? Contact, string Number, DateTime Date, string? Reference, string? Category, string? From, string? To, string? Cc, string Subject, string Body,
    string? SenderName, string? SenderTitle, string? SenderDepartment, string? Signed, string Confidentiality, string Priority, DateTime Printed);
