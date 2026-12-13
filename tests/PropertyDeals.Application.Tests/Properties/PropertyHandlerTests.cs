using Moq;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Common.Paging;
using PropertyDeals.Application.Properties;
using PropertyDeals.Application.Properties.Commands.CreateProperty;
using PropertyDeals.Application.Properties.Queries.GetProperties;
using PropertyDeals.Application.Properties.Queries.GetPropertyById;
using PropertyDeals.Application.Tests.Common;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.Exceptions;

namespace PropertyDeals.Application.Tests.Properties;

public sealed class PropertyHandlerTests
{
    private readonly HandlerTestContext _ctx = new();
    private readonly MockDb _db = new();

    private Task<PropertyDto> GetByIdAsync(int id) =>
        new GetPropertyByIdHandler(_db.Context.Object, _ctx.Cache.Object)
            .Handle(new GetPropertyByIdQuery(id), CancellationToken.None);

    private Task<PagedResult<PropertyDto>> GetListAsync(GetPropertiesQuery query) =>
        new GetPropertiesHandler(_db.Context.Object, _ctx.Cache.Object).Handle(query, CancellationToken.None);

    private Task<int> CreateAsync(CreatePropertyCommand command)
    {
        _ctx.ActAs(new SeededUser(7, RolesEnum.Agent));
        return new CreatePropertyHandler(_db.Context.Object, _ctx.CurrentUser.Object, _ctx.Clock, _ctx.Cache.Object)
            .Handle(command, CancellationToken.None);
    }

    private static GetPropertiesQuery ListQuery(string? city = null, string? sort = null) =>
        new(city, null, null, null, null, null, null, sort);

    private static CreatePropertyCommand NewProperty(string street = "5 Harbour Road") =>
        new(street, "Bergen", null, "5003", "NO", PropertyTypeEnum.House, 750_000m, "NOK", 4);

    private static PropertyDto Dto(int id) =>
        new(id, "9 Cached Lane", "Oslo", null, "0150", "NO", PropertyTypeEnum.Apartment, 1m, "EUR", 1, 1);

    [Fact]
    public async Task GetById_CacheHit_ReturnsTheCachedValueWithoutReadingTheDatabase()
    {
        var cached = Dto(5);
        _ctx.Cache.Setup(c => c.GetAsync<PropertyDto>(PropertyCacheKeys.Details(5), It.IsAny<CancellationToken>()))
            .ReturnsAsync(cached);

        var result = await GetByIdAsync(5);

        Assert.Same(cached, result);
        _db.Context.Verify(c => c.Properties, Times.Never);
        _ctx.Cache.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<PropertyDto>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetById_CacheMiss_ReadsTheDatabaseAndCachesForTenMinutes()
    {
        var property = _db.AddProperty(city: "Trondheim", bedrooms: 3, listedById: 12);

        var result = await GetByIdAsync(property.Id);

        Assert.Equal(property.Id, result.Id);
        Assert.Equal("Trondheim", result.City);
        Assert.Equal(3, result.Bedrooms);
        Assert.Equal(12, result.ListedById);
        _ctx.Cache.Verify(c => c.SetAsync(PropertyCacheKeys.Details(property.Id), result, PropertyCacheKeys.DetailsTtl,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetById_MissingProperty_ThrowsNotFoundAndCachesNothing()
    {
        var exception = await Assert.ThrowsAsync<NotFoundException>(() => GetByIdAsync(404));

        Assert.Equal("property.not_found", exception.Code);
        _ctx.Cache.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<PropertyDto>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetList_UsesTheCurrentListVersionInTheKeyAndCachesForTwoMinutes()
    {
        var query = ListQuery();
        var expectedKey = PropertyCacheKeys.List(4, query);
        _ctx.Cache.Setup(c => c.GetVersionAsync(PropertyCacheKeys.ListVersion, It.IsAny<CancellationToken>())).ReturnsAsync(4);

        var result = await GetListAsync(query);

        _ctx.Cache.Verify(c => c.GetAsync<PagedResult<PropertyDto>>(expectedKey, It.IsAny<CancellationToken>()), Times.Once);
        _ctx.Cache.Verify(c => c.SetAsync(expectedKey, result, PropertyCacheKeys.ListTtl, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetList_CacheHit_ReturnsTheCachedPageWithoutReadingTheDatabase()
    {
        var query = ListQuery(city: "Oslo");
        var cached = new PagedResult<PropertyDto>([Dto(77)], 1, 20, 1);
        _ctx.Cache.Setup(c => c.GetAsync<PagedResult<PropertyDto>>(PropertyCacheKeys.List(0, query), It.IsAny<CancellationToken>()))
            .ReturnsAsync(cached);

        var result = await GetListAsync(query);

        Assert.Same(cached, result);
        _db.Context.Verify(c => c.Properties, Times.Never);
        _ctx.Cache.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<PagedResult<PropertyDto>>(), It.IsAny<TimeSpan>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetList_CacheMiss_FiltersAndSortsInTheDatabase()
    {
        var cheapOslo = _db.AddProperty(city: "Oslo", price: 300_000m);
        var dearOslo = _db.AddProperty(city: "Oslo", price: 500_000m);
        _db.AddProperty(city: "Bergen", price: 900_000m);

        var result = await GetListAsync(ListQuery(city: "oslo", sort: "-price"));

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(new[] { dearOslo.Id, cheapOslo.Id }, result.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task Create_SavesThePropertyListedByTheCurrentUser()
    {
        _db.AllowSave();

        await CreateAsync(NewProperty());

        var property = Assert.Single(_db.Properties);
        Assert.Equal(7, property.ListedById);
        Assert.Equal("5 Harbour Road", property.Address.Street);
        Assert.Equal("Bergen", property.Address.City);
        Assert.Equal(PropertyTypeEnum.House, property.Type);
        Assert.Equal(750_000m, property.Price.Amount);
        Assert.Equal("NOK", property.Price.Currency);
        Assert.Equal(4, property.Bedrooms);
        _db.Context.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_IncrementsTheListVersionOnceAfterSaving()
    {
        var saved = false;
        var savedBeforeIncrement = false;
        _db.AllowSave(() => saved = true);
        _ctx.Cache.Setup(c => c.IncrementVersionAsync(PropertyCacheKeys.ListVersion, It.IsAny<CancellationToken>()))
            .Callback(() => savedBeforeIncrement = saved)
            .Returns(Task.CompletedTask);

        await CreateAsync(NewProperty());

        Assert.True(savedBeforeIncrement);
        _ctx.Cache.Verify(c => c.IncrementVersionAsync(PropertyCacheKeys.ListVersion, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_WhenSavingFails_DoesNotIncrementTheListVersion()
    {
        _db.Context.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Database is down."));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateAsync(NewProperty()));

        _ctx.Cache.Verify(c => c.IncrementVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_InvalidAddress_ThrowsBeforeSavingOrTouchingTheCache()
    {
        await Assert.ThrowsAsync<DomainValidationException>(() => CreateAsync(NewProperty(street: " ")));

        Assert.Empty(_db.Properties);
        _db.Context.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _ctx.Cache.Verify(c => c.IncrementVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
