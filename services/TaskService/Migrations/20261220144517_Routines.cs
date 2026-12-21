using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskService.Migrations
{
    /// <inheritdoc />
    public partial class Routines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "RoutineDate",
                table: "Tasks",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RoutineTemplateId",
                table: "Tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RoutineTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Weekdays = table.Column<int>(type: "integer", nullable: false),
                    TimeOfDayMinutes = table.Column<int>(type: "integer", nullable: true),
                    EstimatedMinutes = table.Column<int>(type: "integer", nullable: false),
                    ReminderMinutesBefore = table.Column<int>(type: "integer", nullable: true),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Tags = table.Column<List<string>>(type: "text[]", nullable: false),
                    Checklist = table.Column<List<string>>(type: "text[]", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    TimeZoneId = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoutineTemplates", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_RoutineTemplateId_RoutineDate",
                table: "Tasks",
                columns: new[] { "RoutineTemplateId", "RoutineDate" },
                unique: true,
                filter: "\"RoutineTemplateId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RoutineTemplates_UserId_IsActive",
                table: "RoutineTemplates",
                columns: new[] { "UserId", "IsActive" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RoutineTemplates");

            migrationBuilder.DropIndex(
                name: "IX_Tasks_RoutineTemplateId_RoutineDate",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "RoutineDate",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "RoutineTemplateId",
                table: "Tasks");
        }
    }
}
