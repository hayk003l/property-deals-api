using System.Reflection;
using Microsoft.EntityFrameworkCore;
using MockQueryable.Moq;
using Moq;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Entities.Base;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.ValueObjects;

namespace PropertyDeals.Application.Tests.Common;

internal sealed class MockDb
{
    private static readonly PropertyInfo IdProperty = typeof(Entity).GetProperty(nameof(Entity.Id))!;

    private readonly Mock<DbSet<Property>> _properties;
    private int _nextId = 1;

    public MockDb()
    {
        _properties = Properties.BuildMockDbSet();
        _properties.Setup(s => s.Add(It.IsAny<Property>())).Callback<Property>(Properties.Add);

        Context.Setup(c => c.Properties).Returns(_properties.Object);
        Context.Setup(c => c.Deals).Returns(() => Deals.BuildMockDbSet().Object);
    }

    public Mock<IAppDbContext> Context { get; } = new(MockBehavior.Strict);

    public List<Property> Properties { get; } = [];

    public List<Deal> Deals { get; } = [];

    public void AllowSave(Action? onSave = null) =>
        Context.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => onSave?.Invoke())
            .ReturnsAsync(1);

    public Property AddProperty(string city = "Oslo",
        decimal price = 300_000m,
        int bedrooms = 2,
        string currency = "EUR",
        int listedById = 1)
    {
        var property = Property.Create(Address.Create("1 Test Street", city, null, "0150", "NO"),
            PropertyTypeEnum.Apartment,
            Money.Create(price, currency),
            bedrooms,
            listedById,
            HandlerTestContext.Now);
        WithId(property);
        Properties.Add(property);
        return property;
    }

    public Deal AddDeal(SeededUser listingAgent,
        DealStatusEnum status = DealStatusEnum.Active,
        params (SeededUser User, ParticipantRoleEnum Role)[] participants)
    {
        var property = AddProperty(listedById: listingAgent.Id);
        var deal = Deal.Create(property.Id, listingAgent.Id, listingAgent.Role, HandlerTestContext.Now);

        foreach (var (user, role) in participants)
        {
            deal.AddParticipant(user.Id, user.Role, role, listingAgent.Id, HandlerTestContext.Now);
        }

        switch (status)
        {
            case DealStatusEnum.Draft:
                break;
            case DealStatusEnum.Active or DealStatusEnum.Cancelled:
                deal.ChangeStatus(status, listingAgent.Id, HandlerTestContext.Now);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Only Draft, Active and Cancelled are needed here.");
        }

        WithId(deal);
        Deals.Add(deal);
        return deal;
    }

    private void WithId(Entity entity) => IdProperty.SetValue(entity, _nextId++);
}
