namespace PropertyDeals.Application.Idempotency;

public sealed record IdempotencyRecord(string RequestHash, bool Completed, int StatusCode, string? Body, string? Location);
