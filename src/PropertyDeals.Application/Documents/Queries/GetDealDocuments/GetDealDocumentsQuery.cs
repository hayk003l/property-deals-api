using MediatR;

namespace PropertyDeals.Application.Documents.Queries.GetDealDocuments;

public sealed record GetDealDocumentsQuery(int DealId) : IRequest<IReadOnlyList<DocumentDto>>;
