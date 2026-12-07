using MediatR;

namespace PropertyDeals.Application.Documents.Queries.GetDocumentDownloadUrl;

public sealed record GetDocumentDownloadUrlQuery(int DealId, int DocumentId) : IRequest<DocumentDownloadDto>;
