using PropertyDeals.Application.Properties;
using PropertyDeals.Application.Properties.Queries.GetProperties;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Tests.Properties;

public class PropertyCacheKeysTests
{
    private static GetPropertiesQuery Query(string? city = null, string? country = null, string? currency = null,
        string? sort = null, int page = 1, decimal? minPrice = null) =>
        new(city, country, null, currency, minPrice, null, null, sort, page);

    [Fact]
    public void Details_UsesTheVersionedPropertyPrefix()
    {
        Assert.Equal("properties:v1:42", PropertyCacheKeys.Details(42));
    }

    [Fact]
    public void List_StartsWithTheVersionedPrefixAndTheListVersion()
    {
        Assert.StartsWith("properties:list:v1:7:", PropertyCacheKeys.List(7, Query()));
    }

    [Fact]
    public void List_FiltersThatDifferOnlyInCase_ShareOneKey()
    {
        Assert.Equal(
            PropertyCacheKeys.List(0, Query(city: "oslo", country: "no", currency: "eur")),
            PropertyCacheKeys.List(0, Query(city: "OSLO", country: "NO", currency: "EUR")));
    }

    [Fact]
    public void List_BlankFilterAndNoFilter_ShareOneKey()
    {
        Assert.Equal(PropertyCacheKeys.List(0, Query(city: "  ")), PropertyCacheKeys.List(0, Query()));
    }

    [Fact]
    public void List_NoSortAndDefaultSort_ShareOneKey()
    {
        Assert.Equal(PropertyCacheKeys.List(0, Query(sort: "id")), PropertyCacheKeys.List(0, Query()));
    }

    [Fact]
    public void List_DifferentVersion_GivesADifferentKey()
    {
        Assert.NotEqual(PropertyCacheKeys.List(0, Query()), PropertyCacheKeys.List(1, Query()));
    }

    public static TheoryData<GetPropertiesQuery> OtherQueries =>
    [
        Query(city: "Bergen"),
        Query(country: "SE"),
        Query(currency: "USD"),
        Query(sort: "-price"),
        Query(page: 2),
        Query(minPrice: 100_000m),
        new GetPropertiesQuery(null, null, PropertyTypeEnum.House, null, null, null, null, null),
        new GetPropertiesQuery(null, null, null, null, null, 500_000m, null, null),
        new GetPropertiesQuery(null, null, null, null, null, null, 3, null),
        new GetPropertiesQuery(null, null, null, null, null, null, null, null, PageSize: 50)
    ];

    [Theory]
    [MemberData(nameof(OtherQueries))]
    public void List_AnyOtherFilter_GivesADifferentKey(GetPropertiesQuery other)
    {
        Assert.NotEqual(PropertyCacheKeys.List(0, Query()), PropertyCacheKeys.List(0, other));
    }
}
