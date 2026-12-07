using MediatR;

namespace PropertyDeals.Application.Documents.Commands.DeleteDocument;

public sealed record DeleteDocumentCommand(int DealId, int DocumentId) : IRequest;
