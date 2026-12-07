namespace PropertyDeals.Application.Documents;

public sealed record DocumentDownloadDto(string DownloadUrl, DateTime ExpiresOnUtc);
