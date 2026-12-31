using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommandSynergy.Infrastructure.AccountStorage.Migrations
{
    /// <inheritdoc />
    public partial class RemoveUnusedAccountLibraryMigrationState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_library_migrations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account_library_migrations",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceRecordId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_library_migrations", x => new { x.AccountId, x.SourceRecordId });
                    table.CheckConstraint("CK_account_library_migrations_status", "\"Status\" IN ('Pending', 'Complete', 'Failed')");
                    table.ForeignKey(
                        name: "FK_account_library_migrations_accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }
    }
}
