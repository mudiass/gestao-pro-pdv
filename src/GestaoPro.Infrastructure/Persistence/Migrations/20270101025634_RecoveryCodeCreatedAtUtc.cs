using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GestaoPro.Infrastructure.Persistence.Migrations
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
                type: "TEXT",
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
