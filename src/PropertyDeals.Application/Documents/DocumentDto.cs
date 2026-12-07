namespace PropertyDeals.Application.Documents;

public sealed record DocumentDto(
    int Id,
    string FileName,
    string ContentType,
    long SizeBytes,
    int UploadedBy,
    DateTime UploadedOnUtc);
