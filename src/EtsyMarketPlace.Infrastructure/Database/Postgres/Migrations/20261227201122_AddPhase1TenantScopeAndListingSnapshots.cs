using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace EtsyMarketPlace.Infrastructure.Database.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddPhase1TenantScopeAndListingSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tracking_items_entity_type_external_key",
                table: "tracking_items");

            migrationBuilder.AddColumn<string>(
                name: "owner_user_id",
                table: "tracking_items",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shop_id",
                table: "tracking_items",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "owner_user_id",
                table: "listing_ab_tests",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shop_id",
                table: "listing_ab_tests",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "owner_user_id",
                table: "batch_queue_items",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shop_id",
                table: "batch_queue_items",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "listing_revision_snapshots",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    shop_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    listing_id = table.Column<long>(type: "bigint", nullable: false),
                    owner_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    source = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: "update-listing"),
                    title = table.Column<string>(type: "text", nullable: false, defaultValue: ""),
                    description = table.Column<string>(type: "text", nullable: false, defaultValue: ""),
                    tags_json = table.Column<string>(type: "text", nullable: false, defaultValue: "[]"),
                    materials_json = table.Column<string>(type: "text", nullable: false, defaultValue: "[]"),
                    price_usd = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    quantity = table.Column<int>(type: "integer", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_listing_revision_snapshots", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tracking_items_shop_id",
                table: "tracking_items",
                column: "shop_id");

            migrationBuilder.CreateIndex(
                name: "IX_tracking_items_shop_id_entity_type_external_key",
                table: "tracking_items",
                columns: new[] { "shop_id", "entity_type", "external_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_listing_ab_tests_shop_id_created_at",
                table: "listing_ab_tests",
                columns: new[] { "shop_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_batch_queue_items_shop_id_status",
                table: "batch_queue_items",
                columns: new[] { "shop_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_listing_revision_snapshots_shop_id_listing_id_created_at_utc",
                table: "listing_revision_snapshots",
                columns: new[] { "shop_id", "listing_id", "created_at_utc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "listing_revision_snapshots");

            migrationBuilder.DropIndex(
                name: "IX_tracking_items_shop_id",
                table: "tracking_items");

            migrationBuilder.DropIndex(
                name: "IX_tracking_items_shop_id_entity_type_external_key",
                table: "tracking_items");

            migrationBuilder.DropIndex(
                name: "IX_listing_ab_tests_shop_id_created_at",
                table: "listing_ab_tests");

            migrationBuilder.DropIndex(
                name: "IX_batch_queue_items_shop_id_status",
                table: "batch_queue_items");

            migrationBuilder.DropColumn(
                name: "owner_user_id",
                table: "tracking_items");

            migrationBuilder.DropColumn(
                name: "shop_id",
                table: "tracking_items");

            migrationBuilder.DropColumn(
                name: "owner_user_id",
                table: "listing_ab_tests");

            migrationBuilder.DropColumn(
                name: "shop_id",
                table: "listing_ab_tests");

            migrationBuilder.DropColumn(
                name: "owner_user_id",
                table: "batch_queue_items");

            migrationBuilder.DropColumn(
                name: "shop_id",
                table: "batch_queue_items");

            migrationBuilder.CreateIndex(
                name: "IX_tracking_items_entity_type_external_key",
                table: "tracking_items",
                columns: new[] { "entity_type", "external_key" },
                unique: true);
        }
    }
}
