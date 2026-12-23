using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EtsyMarketPlace.Infrastructure.Database.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddFeatureFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "feature_flags",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    display_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    rollout_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Public"),
                    beta_user_ids_json = table.Column<string>(type: "text", nullable: false, defaultValue: "[]"),
                    beta_shop_ids_json = table.Column<string>(type: "text", nullable: false, defaultValue: "[]"),
                    updated_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false, defaultValue: "system"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feature_flags", x => x.key);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "feature_flags");
        }
    }
}
