using MediatR;
using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Deals.Queries.GetDealById;

public sealed class GetDealByIdHandler(IAppDbContext dbContext, ICurrentUser currentUser) : IRequestHandler<GetDealByIdQuery, DealDetailsDto>
{
    public async Task<DealDetailsDto> Handle(GetDealByIdQuery request, CancellationToken cancellationToken)
    {
        var query = dbContext.Deals.AsNoTracking();

        if (currentUser.Role != RolesEnum.Admin)
        {
            query = query.VisibleTo(currentUser.UserId);
        }

        // Roles are stored as text, so OrderBy(p => p.Role) would sort alphabetically in SQL.
        // The CASE expression keeps the enum order: ListingAgent, BuyerAgent, Buyer, Seller.
        return await query
            .Where(d => d.Id == request.Id)
            .Select(d => new DealDetailsDto(d.Id,
                d.PropertyId,
                dbContext.Properties.Where(p => p.Id == d.PropertyId).Select(p => p.Address.City + ", " + p.Address.Street).First(),
                d.Status,
                d.ClosingDate,
                d.CreatedBy,
                d.DealParticipants
                    .OrderBy(p => p.Role == ParticipantRoleEnum.ListingAgent ? 1
                        : p.Role == ParticipantRoleEnum.BuyerAgent ? 2
                        : p.Role == ParticipantRoleEnum.Buyer ? 3
                        : 4)
                    .ThenBy(p => p.UserId)
                    .Select(p => new DealParticipantDto(p.UserId, p.Role))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Deal", request.Id);
    }
}
