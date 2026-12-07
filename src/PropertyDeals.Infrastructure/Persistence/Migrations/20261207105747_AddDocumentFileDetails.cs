using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropertyDeals.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentFileDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "content_type",
                table: "documents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "created_on_utc",
                table: "documents",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<long>(
                name: "size_bytes",
                table: "documents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "uploaded_on_utc",
                table: "documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE documents SET content_type = CASE lower(substring(s3_key from '\.[^.]+$'))
                    WHEN '.pdf'  THEN 'application/pdf'
                    WHEN '.doc'  THEN 'application/msword'
                    WHEN '.docx' THEN 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
                    WHEN '.jpg'  THEN 'image/jpeg'
                    WHEN '.jpeg' THEN 'image/jpeg'
                    WHEN '.png'  THEN 'image/png'
                END;

                UPDATE documents SET created_on_utc = now();

                UPDATE documents SET uploaded_on_utc = now() WHERE status = 'Uploaded';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "content_type",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "created_on_utc",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "size_bytes",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "uploaded_on_utc",
                table: "documents");
        }
    }
}
