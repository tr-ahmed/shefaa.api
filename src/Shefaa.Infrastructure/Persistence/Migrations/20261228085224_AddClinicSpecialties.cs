using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shefaa.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClinicSpecialties : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClinicSpecialties",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClinicId = table.Column<int>(type: "int", nullable: false),
                    SpecialtyId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClinicSpecialties", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClinicSpecialties_Clinics_ClinicId",
                        column: x => x.ClinicId,
                        principalTable: "Clinics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClinicSpecialties_Specialties_SpecialtyId",
                        column: x => x.SpecialtyId,
                        principalTable: "Specialties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-clinicadmin",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 28, 8, 52, 22, 416, DateTimeKind.Utc).AddTicks(5483));

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-clinicstaff",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 28, 8, 52, 22, 416, DateTimeKind.Utc).AddTicks(5481));

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-doctor",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 28, 8, 52, 22, 416, DateTimeKind.Utc).AddTicks(5479));

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-patient",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 28, 8, 52, 22, 416, DateTimeKind.Utc).AddTicks(5082));

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-sysadmin",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 28, 8, 52, 22, 416, DateTimeKind.Utc).AddTicks(5484));

            migrationBuilder.CreateIndex(
                name: "IX_ClinicSpecialties_ClinicId_SpecialtyId",
                table: "ClinicSpecialties",
                columns: new[] { "ClinicId", "SpecialtyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClinicSpecialties_SpecialtyId",
                table: "ClinicSpecialties",
                column: "SpecialtyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClinicSpecialties");

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-clinicadmin",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 15, 10, 2, 31, 396, DateTimeKind.Utc).AddTicks(3792));

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-clinicstaff",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 15, 10, 2, 31, 396, DateTimeKind.Utc).AddTicks(3791));

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-doctor",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 15, 10, 2, 31, 396, DateTimeKind.Utc).AddTicks(3789));

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-patient",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 15, 10, 2, 31, 396, DateTimeKind.Utc).AddTicks(3441));

            migrationBuilder.UpdateData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: "role-sysadmin",
                column: "CreatedAt",
                value: new DateTime(2026, 12, 15, 10, 2, 31, 396, DateTimeKind.Utc).AddTicks(3793));
        }
    }
}
