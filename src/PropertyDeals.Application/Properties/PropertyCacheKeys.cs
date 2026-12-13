using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PropertyDeals.Application.Properties.Queries.GetProperties;

namespace PropertyDeals.Application.Properties;

public static class PropertyCacheKeys
{
    public static readonly TimeSpan DetailsTtl = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ListTtl = TimeSpan.FromMinutes(2);
    public const string ListVersion = "properties:list-version";

    public static string Details(int id) => $"properties:v1:{id}";

    public static string List(long version, GetPropertiesQuery query)
    {
        var filters = string.Join('|',
            Normalize(query.City)?.ToLowerInvariant(),
            Normalize(query.Country)?.ToUpperInvariant(),
            query.Type,
            Normalize(query.Currency)?.ToUpperInvariant(),
            query.MinPrice?.ToString(CultureInfo.InvariantCulture),
            query.MaxPrice?.ToString(CultureInfo.InvariantCulture),
            query.MinBedrooms,
            query.Sort ?? "id",
            query.Page,
            query.PageSize);

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(filters)));
        return $"properties:list:v1:{version}:{hash}";
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
