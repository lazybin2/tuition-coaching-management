using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TuitionCoaching.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExamSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DayReminderSentAt",
                table: "exams",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DurationMinutes",
                table: "exams",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "HourReminderSentAt",
                table: "exams",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsCancelled",
                table: "exams",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Location",
                table: "exams",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScheduleVersion",
                table: "exams",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "StartTime",
                table: "exams",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Subject",
                table: "exams",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Syllabus",
                table: "exams",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_exams_Date_IsCancelled",
                table: "exams",
                columns: new[] { "Date", "IsCancelled" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_exams_Date_IsCancelled",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "DayReminderSentAt",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "DurationMinutes",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "HourReminderSentAt",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "IsCancelled",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "Location",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "ScheduleVersion",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "StartTime",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "Subject",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "Syllabus",
                table: "exams");
        }
    }
}
