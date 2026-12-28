using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EtsyMarketPlace.Infrastructure.Database.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddAiGatewayTelemetryColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "latency_ms",
                table: "ai_usage_history",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "prompt_template_version",
                table: "ai_usage_history",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "repair_iterations",
                table: "ai_usage_history",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "latency_ms",
                table: "ai_usage_history");

            migrationBuilder.DropColumn(
                name: "prompt_template_version",
                table: "ai_usage_history");

            migrationBuilder.DropColumn(
                name: "repair_iterations",
                table: "ai_usage_history");
        }
    }
}
