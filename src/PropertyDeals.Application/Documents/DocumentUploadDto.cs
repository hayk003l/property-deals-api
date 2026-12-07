namespace PropertyDeals.Application.Documents;

public sealed record DocumentUploadDto(int DocumentId, string UploadUrl, string ContentType, DateTime ExpiresOnUtc);
