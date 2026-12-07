using MediatR;

namespace PropertyDeals.Application.Documents.Commands.RequestDocumentUpload;

public sealed record RequestDocumentUploadCommand(int DealId, string FileName) : IRequest<DocumentUploadDto>;
