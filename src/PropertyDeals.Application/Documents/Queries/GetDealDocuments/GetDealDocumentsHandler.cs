using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Deals;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Documents.Queries.GetDealDocuments;

public sealed class GetDealDocumentsHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IRequestHandler<GetDealDocumentsQuery, IReadOnlyList<DocumentDto>>
{
    public async Task<IReadOnlyList<DocumentDto>> Handle(GetDealDocumentsQuery request, CancellationToken cancellationToken)
    {
        var canSeeDeal = await dbContext.Deals
            .VisibleTo(currentUser)
            .AnyAsync(d => d.Id == request.DealId, cancellationToken);

        if (!canSeeDeal)
        {
            throw new NotFoundException("Deal", request.DealId);
        }

        return await dbContext.Documents
            .AsNoTracking()
            .Where(d => d.DealId == request.DealId && d.Status == DocumentStatusEnum.Uploaded)
            .OrderByDescending(d => d.UploadedOnUtc)
            .ThenByDescending(d => d.Id)
            .Select(d => new DocumentDto(
                d.Id,
                d.FileName,
                d.ContentType,
                d.SizeBytes ?? 0,
                d.UploadedBy,
                d.UploadedOnUtc ?? d.CreatedOnUtc))
            .ToListAsync(cancellationToken);
    }
}
