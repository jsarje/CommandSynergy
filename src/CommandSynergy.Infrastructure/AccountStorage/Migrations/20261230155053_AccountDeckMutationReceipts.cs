using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommandSynergy.Infrastructure.AccountStorage.Migrations
{
    /// <inheritdoc />
    public partial class AccountDeckMutationReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account_deck_mutation_receipts",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MutationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    ResponseJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_deck_mutation_receipts", x => new { x.AccountId, x.MutationId });
                    table.CheckConstraint("CK_account_deck_mutation_receipts_request_hash_length", "octet_length(\"RequestHash\") = 32");
                    table.ForeignKey(
                        name: "FK_account_deck_mutation_receipts_accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_deck_mutation_receipts");
        }
    }
}
