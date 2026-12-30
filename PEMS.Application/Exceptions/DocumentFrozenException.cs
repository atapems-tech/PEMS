namespace PEMS.Application.Exceptions;

/// <summary>Thrown where the document is saved, not only a hidden button in a view: a direct HTTP request must be refused too.</summary>
public class DocumentFrozenException : Exception
{
    public DocumentFrozenException(string message) : base(message)
    {
    }
}
