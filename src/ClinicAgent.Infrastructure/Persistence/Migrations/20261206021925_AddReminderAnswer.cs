using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClinicAgent.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReminderAnswer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ReminderAnsweredAt",
                table: "Appointments",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReminderAnsweredAt",
                table: "Appointments");
        }
    }
}
