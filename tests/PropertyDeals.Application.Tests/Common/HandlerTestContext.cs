using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Application.Caching;
using PropertyDeals.Application.Tests.Documents;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.ValueObjects;
using PropertyDeals.Infrastructure.Persistence;

namespace PropertyDeals.Application.Tests.Common;

public sealed record SeededUser(int Id, RolesEnum Role);

internal sealed class HandlerTestContext
{
    public static readonly DateTime Now = new(2026, 4, 1, 9, 0, 0, DateTimeKind.Utc);
    public static readonly DateOnly ClosingDate = DateOnly.FromDateTime(Now).AddDays(30);

    private readonly string _databaseName = Guid.NewGuid().ToString();

    public Mock<ICurrentUser> CurrentUser { get; } = new(MockBehavior.Strict);
    public Mock<ICache> Cache { get; } = new();
    public TimeProvider Clock { get; } = new FixedTimeProvider(Now);

    public AppDbContext NewDbContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(_databaseName)
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    public void ActAs(SeededUser user)
    {
        CurrentUser.Setup(u => u.UserId).Returns(user.Id);
        CurrentUser.Setup(u => u.Role).Returns(user.Role);
    }

    public async Task<SeededUser> AddUserAsync(RolesEnum role)
    {
        var user = User.Create(Email.Create($"{Guid.NewGuid():N}@handlers.test"), "not-a-real-hash", role, Now);
        user.ClearDomainEvents();

        await using var db = NewDbContext();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return new SeededUser(user.Id, role);
    }

    public async Task<int> AddPropertyAsync(int listedById,
        string city = "Oslo",
        decimal price = 300_000m,
        int bedrooms = 2,
        string currency = "EUR",
        PropertyTypeEnum type = PropertyTypeEnum.Apartment)
    {
        var property = Property.Create(Address.Create("1 Test Street", city, null, "0150", "NO"),
            type,
            Money.Create(price, currency),
            bedrooms,
            listedById,
            Now);

        await using var db = NewDbContext();
        db.Properties.Add(property);
        await db.SaveChangesAsync();
        return property.Id;
    }

    public async Task<int> AddDealAsync(SeededUser listingAgent,
        DealStatusEnum status = DealStatusEnum.Active,
        params (SeededUser User, ParticipantRoleEnum Role)[] participants)
    {
        var propertyId = await AddPropertyAsync(listingAgent.Id);
        var deal = Deal.Create(propertyId, listingAgent.Id, listingAgent.Role, Now);

        foreach (var (user, role) in participants)
        {
            deal.AddParticipant(user.Id, user.Role, role, listingAgent.Id, Now);
        }

        foreach (var step in PathTo(status))
        {
            deal.ChangeStatus(step, listingAgent.Id, Now, step == DealStatusEnum.UnderContract ? ClosingDate : null);
        }

        deal.ClearDomainEvents();

        await using var db = NewDbContext();
        db.Deals.Add(deal);
        await db.SaveChangesAsync();
        return deal.Id;
    }

    public async Task<Deal> ReloadDealAsync(int dealId)
    {
        await using var db = NewDbContext();
        return await db.Deals.AsNoTracking().Include(d => d.DealParticipants).SingleAsync(d => d.Id == dealId);
    }

    private static DealStatusEnum[] PathTo(DealStatusEnum status) => status switch
    {
        DealStatusEnum.Draft => [],
        DealStatusEnum.Active => [DealStatusEnum.Active],
        DealStatusEnum.UnderContract => [DealStatusEnum.Active, DealStatusEnum.UnderContract],
        DealStatusEnum.Closing => [DealStatusEnum.Active, DealStatusEnum.UnderContract, DealStatusEnum.Closing],
        DealStatusEnum.Closed => [DealStatusEnum.Active, DealStatusEnum.UnderContract, DealStatusEnum.Closing, DealStatusEnum.Closed],
        DealStatusEnum.Cancelled => [DealStatusEnum.Cancelled],
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };
}
