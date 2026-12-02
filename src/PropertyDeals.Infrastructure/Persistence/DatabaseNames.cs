namespace PropertyDeals.Infrastructure.Persistence;

/// <summary>
/// Database object names that code outside the EF configuration depends on,
/// e.g. the API maps a violation of a specific constraint to its own error code.
/// </summary>
public static class DatabaseNames
{
    /// <summary>Partial unique index: at most one open (not Closed/Cancelled) deal per property.</summary>
    public const string OpenDealPerPropertyIndex = "ux_deals_property_id_open";

    /// <summary>Expression index on lower(address_city); created with raw SQL in a migration.</summary>
    public const string PropertiesLowerCityIndex = "ix_properties_lower_address_city";

    /// <summary>Shadow property mapped to PostgreSQL's xmin system column, used as a concurrency token.</summary>
    public const string RowVersion = "Version";
}
