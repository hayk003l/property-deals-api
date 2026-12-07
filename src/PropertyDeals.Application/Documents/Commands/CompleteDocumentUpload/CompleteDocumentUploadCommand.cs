using MediatR;

namespace PropertyDeals.Application.Documents.Commands.CompleteDocumentUpload;

public sealed record CompleteDocumentUploadCommand(int DealId, int DocumentId) : IRequest;
