using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TuitionCoaching.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTuitionCycles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "student_plans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    DaysPerCycle = table.Column<int>(type: "integer", nullable: true),
                    WeekDays = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CountStudentAbsent = table.Column<bool>(type: "boolean", nullable: false),
                    CycleFee = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_student_plans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_student_plans_enrollments_EnrollmentId",
                        column: x => x.EnrollmentId,
                        principalTable: "enrollments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tuition_cycles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    TargetDays = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tuition_cycles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_tuition_cycles_student_plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "student_plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cycle_days",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CycleId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    IsCounted = table.Column<bool>(type: "boolean", nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    MakeupForDayId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cycle_days", x => x.Id);
                    table.ForeignKey(
                        name: "FK_cycle_days_tuition_cycles_CycleId",
                        column: x => x.CycleId,
                        principalTable: "tuition_cycles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_cycle_days_CycleId",
                table: "cycle_days",
                column: "CycleId");

            migrationBuilder.CreateIndex(
                name: "IX_cycle_days_MakeupForDayId",
                table: "cycle_days",
                column: "MakeupForDayId");

            migrationBuilder.CreateIndex(
                name: "IX_cycle_days_OrganizationId",
                table: "cycle_days",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_cycle_days_PlanId_Date",
                table: "cycle_days",
                columns: new[] { "PlanId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_student_plans_EnrollmentId",
                table: "student_plans",
                column: "EnrollmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_student_plans_OrganizationId",
                table: "student_plans",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_tuition_cycles_OrganizationId",
                table: "tuition_cycles",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_tuition_cycles_PlanId_Number",
                table: "tuition_cycles",
                columns: new[] { "PlanId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tuition_cycles_PlanId_Status",
                table: "tuition_cycles",
                columns: new[] { "PlanId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_tuition_cycles_Status_EndDate",
                table: "tuition_cycles",
                columns: new[] { "Status", "EndDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cycle_days");

            migrationBuilder.DropTable(
                name: "tuition_cycles");

            migrationBuilder.DropTable(
                name: "student_plans");
        }
    }
}
