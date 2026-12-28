namespace PEMS.Application.Exceptions;

/// <summary>باید در لایه‌ی Persistence/Application پرتاب شود - نه فقط با پنهان‌کردن دکمه در View، چون درخواست مستقیم HTTP باید هم همین‌جا رد شود.</summary>
public class DocumentFrozenException : Exception
{
    public DocumentFrozenException(string message) : base(message)
    {
    }
}
