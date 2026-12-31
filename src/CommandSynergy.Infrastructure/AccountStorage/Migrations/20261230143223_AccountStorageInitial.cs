using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommandSynergy.Infrastructure.AccountStorage.Migrations
{
    /// <inheritdoc />
    public partial class AccountStorageInitial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    NormalizedEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_accounts", x => x.Id);
                    table.CheckConstraint("CK_accounts_normalized_email", "\"NormalizedEmail\" = lower(\"NormalizedEmail\")");
                });

            migrationBuilder.CreateTable(
                name: "otp_challenges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    NormalizedEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    CodeHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DeliveryFailedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_otp_challenges", x => x.Id);
                    table.CheckConstraint("CK_otp_challenges_attempt_count", "\"AttemptCount\" >= 0");
                    table.CheckConstraint("CK_otp_challenges_code_hash_length", "octet_length(\"CodeHash\") = 32");
                    table.CheckConstraint("CK_otp_challenges_expiry", "\"ExpiresAtUtc\" > \"CreatedAtUtc\"");
                    table.CheckConstraint("CK_otp_challenges_status", "\"Status\" IN ('Pending', 'Consumed', 'DeliveryFailed', 'Superseded', 'Exhausted')");
                });

            migrationBuilder.CreateTable(
                name: "account_decks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ImportedDeckId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    RevisionNumber = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_decks", x => x.Id);
                    table.UniqueConstraint("AK_account_decks_AccountId_ImportedDeckId", x => new { x.AccountId, x.ImportedDeckId });
                    table.CheckConstraint("CK_account_decks_revision", "\"RevisionNumber\" >= 1");
                    table.ForeignKey(
                        name: "FK_account_decks_accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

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

            migrationBuilder.CreateTable(
                name: "account_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceChallengeId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_sessions", x => x.Id);
                    table.CheckConstraint("CK_account_sessions_expiry", "\"ExpiresAtUtc\" > \"CreatedAtUtc\"");
                    table.ForeignKey(
                        name: "FK_account_sessions_accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_account_sessions_otp_challenges_SourceChallengeId",
                        column: x => x.SourceChallengeId,
                        principalTable: "otp_challenges",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "account_deck_revisions",
                columns: table => new
                {
                    AccountDeckId = table.Column<Guid>(type: "uuid", nullable: false),
                    RevisionNumber = table.Column<long>(type: "bigint", nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_deck_revisions", x => new { x.AccountDeckId, x.RevisionNumber });
                    table.CheckConstraint("CK_account_deck_revisions_revision", "\"RevisionNumber\" >= 1");
                    table.ForeignKey(
                        name: "FK_account_deck_revisions_account_decks_AccountDeckId",
                        column: x => x.AccountDeckId,
                        principalTable: "account_decks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "account_libraries",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActiveImportedDeckId = table.Column<string>(type: "character varying(128)", nullable: true),
                    RevisionNumber = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_libraries", x => x.AccountId);
                    table.CheckConstraint("CK_account_libraries_revision", "\"RevisionNumber\" >= 0");
                    table.ForeignKey(
                        name: "FK_account_libraries_account_decks_AccountId_ActiveImportedDec~",
                        columns: x => new { x.AccountId, x.ActiveImportedDeckId },
                        principalTable: "account_decks",
                        principalColumns: new[] { "AccountId", "ImportedDeckId" });
                    table.ForeignKey(
                        name: "FK_account_libraries_accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_account_libraries_AccountId_ActiveImportedDeckId",
                table: "account_libraries",
                columns: new[] { "AccountId", "ActiveImportedDeckId" });

            migrationBuilder.CreateIndex(
                name: "IX_account_sessions_AccountId",
                table: "account_sessions",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_account_sessions_SourceChallengeId",
                table: "account_sessions",
                column: "SourceChallengeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_accounts_NormalizedEmail",
                table: "accounts",
                column: "NormalizedEmail",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_otp_challenges_NormalizedEmail",
                table: "otp_challenges",
                column: "NormalizedEmail",
                unique: true,
                filter: "\"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_otp_challenges_NormalizedEmail_CreatedAtUtc",
                table: "otp_challenges",
                columns: new[] { "NormalizedEmail", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_deck_revisions");

            migrationBuilder.DropTable(
                name: "account_libraries");

            migrationBuilder.DropTable(
                name: "account_library_migrations");

            migrationBuilder.DropTable(
                name: "account_sessions");

            migrationBuilder.DropTable(
                name: "account_decks");

            migrationBuilder.DropTable(
                name: "otp_challenges");

            migrationBuilder.DropTable(
                name: "accounts");
        }
    }
}
