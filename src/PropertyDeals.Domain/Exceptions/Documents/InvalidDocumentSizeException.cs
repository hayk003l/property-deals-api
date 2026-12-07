using PropertyDeals.Domain.Entities;

namespace PropertyDeals.Domain.Exceptions.Documents;

public sealed class InvalidDocumentSizeException : DomainException
{
    public long SizeBytes { get; }

    public InvalidDocumentSizeException(long sizeBytes) : base("document.invalid_size", sizeBytes <= 0
            ? "The uploaded file is empty."
            : $"The uploaded file is {sizeBytes} bytes; the limit is {Document.MaxSizeBytes} bytes.")
    {
        SizeBytes = sizeBytes;
    }
}
