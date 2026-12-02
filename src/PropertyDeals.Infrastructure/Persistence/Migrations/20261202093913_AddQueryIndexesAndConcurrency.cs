using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropertyDeals.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddQueryIndexesAndConcurrency : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<uint>(
            name: "xmin",
            table: "properties",
            type: "xid",
            rowVersion: true,
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.AddColumn<uint>(
            name: "xmin",
            table: "deals",
            type: "xid",
            rowVersion: true,
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.CreateIndex(
            name: "ux_deals_property_id_open",
            table: "deals",
            column: "property_id",
            unique: true,
            filter: "status NOT IN ('Closed', 'Cancelled')");

        migrationBuilder.Sql($"CREATE INDEX {DatabaseNames.PropertiesLowerCityIndex} ON properties (lower(address_city));");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_deals_property_id_open",
            table: "deals");

        migrationBuilder.DropColumn(
            name: "xmin",
            table: "properties");

        migrationBuilder.DropColumn(
            name: "xmin",
            table: "deals");

        migrationBuilder.Sql($"DROP INDEX {DatabaseNames.PropertiesLowerCityIndex};");
    }
}
