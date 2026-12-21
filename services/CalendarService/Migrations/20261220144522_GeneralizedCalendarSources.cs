using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CalendarService.Migrations
{
    /// <inheritdoc />
    public partial class GeneralizedCalendarSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSourceEventAt",
                table: "Events",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceId",
                table: "Events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceKind",
                table: "Events",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Events_SourceKind_SourceId",
                table: "Events",
                columns: new[] { "SourceKind", "SourceId" },
                unique: true,
                filter: "\"SourceKind\" IS NOT NULL AND \"SourceId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Events_SourceKind_SourceId",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "LastSourceEventAt",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "SourceId",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "SourceKind",
                table: "Events");
        }
    }
}
