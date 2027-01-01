using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GestaoPro.PostgresMigrations.Migrations
{
    /// <inheritdoc />
    public partial class RecoveryCodeCreatedAtUtc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RecoveryCodeCreatedAtUtc",
                table: "UserAccounts",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RecoveryCodeCreatedAtUtc",
                table: "UserAccounts");
        }
    }
}
