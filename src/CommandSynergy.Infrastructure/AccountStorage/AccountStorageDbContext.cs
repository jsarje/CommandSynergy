using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql.EntityFrameworkCore.PostgreSQL;

namespace CommandSynergy.Infrastructure.AccountStorage;

public sealed class AccountStorageDbContext(DbContextOptions<AccountStorageDbContext> options) : DbContext(options)
{
    internal DbSet<AccountEntity> Accounts => Set<AccountEntity>();

    internal DbSet<OtpChallengeEntity> OtpChallenges => Set<OtpChallengeEntity>();

    internal DbSet<AccountSessionEntity> AccountSessions => Set<AccountSessionEntity>();

    internal DbSet<AccountLibraryEntity> AccountLibraries => Set<AccountLibraryEntity>();

    internal DbSet<AccountDeckEntity> AccountDecks => Set<AccountDeckEntity>();

    internal DbSet<AccountDeckRevisionEntity> AccountDeckRevisions => Set<AccountDeckRevisionEntity>();

    internal DbSet<AccountDeckMutationReceiptEntity> AccountDeckMutationReceipts => Set<AccountDeckMutationReceiptEntity>();

    internal DbSet<AccountLibraryMigrationEntity> AccountLibraryMigrations => Set<AccountLibraryMigrationEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AccountEntity>(entity =>
        {
            entity.ToTable("accounts", table =>
                table.HasCheckConstraint("CK_accounts_normalized_email", "\"NormalizedEmail\" = lower(\"NormalizedEmail\")"));
            entity.HasKey(account => account.Id);
            entity.HasIndex(account => account.NormalizedEmail).IsUnique();
            entity.Property(account => account.NormalizedEmail).HasMaxLength(254).IsRequired();
            entity.Property(account => account.CreatedAtUtc).IsRequired();
        });

        modelBuilder.Entity<OtpChallengeEntity>(entity =>
        {
            entity.ToTable("otp_challenges", table =>
            {
                table.HasCheckConstraint("CK_otp_challenges_code_hash_length", "octet_length(\"CodeHash\") = 32");
                table.HasCheckConstraint("CK_otp_challenges_attempt_count", "\"AttemptCount\" >= 0");
                table.HasCheckConstraint("CK_otp_challenges_expiry", "\"ExpiresAtUtc\" > \"CreatedAtUtc\"");
                table.HasCheckConstraint(
                    "CK_otp_challenges_status",
                    "\"Status\" IN ('Pending', 'Consumed', 'DeliveryFailed', 'Superseded', 'Exhausted')");
            });
            entity.HasKey(challenge => challenge.Id);
            entity.HasIndex(challenge => new { challenge.NormalizedEmail, challenge.CreatedAtUtc });
            entity.HasIndex(challenge => challenge.NormalizedEmail)
                .IsUnique()
                .HasFilter("\"Status\" = 'Pending'");
            entity.Property(challenge => challenge.NormalizedEmail).HasMaxLength(254).IsRequired();
            entity.Property(challenge => challenge.CodeHash).HasColumnType("bytea").IsRequired();
            entity.Property(challenge => challenge.Status).HasMaxLength(32).IsRequired();
            entity.Property(challenge => challenge.AttemptCount).HasDefaultValue(0);
            entity.Property(challenge => challenge.CreatedAtUtc).IsRequired();
            entity.Property(challenge => challenge.ExpiresAtUtc).IsRequired();
        });

        modelBuilder.Entity<AccountSessionEntity>(entity =>
        {
            entity.ToTable("account_sessions", table =>
                table.HasCheckConstraint("CK_account_sessions_expiry", "\"ExpiresAtUtc\" > \"CreatedAtUtc\""));
            entity.HasKey(session => session.Id);
            entity.HasIndex(session => session.AccountId);
            entity.HasIndex(session => session.SourceChallengeId).IsUnique();
            entity.Property(session => session.CreatedAtUtc).IsRequired();
            entity.Property(session => session.ExpiresAtUtc).IsRequired();
            entity.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(session => session.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<OtpChallengeEntity>()
                .WithOne()
                .HasForeignKey<AccountSessionEntity>(session => session.SourceChallengeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AccountLibraryEntity>(entity =>
        {
            entity.ToTable("account_libraries", table =>
                table.HasCheckConstraint("CK_account_libraries_revision", "\"RevisionNumber\" >= 0"));
            entity.HasKey(library => library.AccountId);
            entity.Property(library => library.RevisionNumber).HasDefaultValue(0L);
            entity.Property(library => library.UpdatedAtUtc).IsRequired();
            entity.HasOne<AccountEntity>()
                .WithOne()
                .HasForeignKey<AccountLibraryEntity>(library => library.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AccountDeckEntity>()
                .WithMany()
                .HasForeignKey(library => new { library.AccountId, library.ActiveImportedDeckId })
                .HasPrincipalKey(deck => new { deck.AccountId, deck.ImportedDeckId })
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<AccountDeckEntity>(entity =>
        {
            entity.ToTable("account_decks", table =>
                table.HasCheckConstraint("CK_account_decks_revision", "\"RevisionNumber\" >= 1"));
            entity.HasKey(deck => deck.Id);
            entity.HasAlternateKey(deck => new { deck.AccountId, deck.ImportedDeckId });
            entity.Property(deck => deck.ImportedDeckId).HasMaxLength(128).IsRequired();
            entity.Property(deck => deck.Name).HasMaxLength(256).IsRequired();
            entity.Property(deck => deck.PayloadJson).HasColumnType("jsonb").IsRequired();
            entity.Property(deck => deck.RevisionNumber).HasDefaultValue(1L);
            entity.Property(deck => deck.CreatedAtUtc).IsRequired();
            entity.Property(deck => deck.UpdatedAtUtc).IsRequired();
            entity.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(deck => deck.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountDeckRevisionEntity>(entity =>
        {
            entity.ToTable("account_deck_revisions", table =>
                table.HasCheckConstraint("CK_account_deck_revisions_revision", "\"RevisionNumber\" >= 1"));
            entity.HasKey(revision => new { revision.AccountDeckId, revision.RevisionNumber });
            entity.Property(revision => revision.PayloadJson).HasColumnType("jsonb").IsRequired();
            entity.Property(revision => revision.CreatedAtUtc).IsRequired();
            entity.HasOne<AccountDeckEntity>()
                .WithMany()
                .HasForeignKey(revision => revision.AccountDeckId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountDeckMutationReceiptEntity>(entity =>
        {
            entity.ToTable("account_deck_mutation_receipts", table =>
                table.HasCheckConstraint(
                    "CK_account_deck_mutation_receipts_request_hash_length",
                    "octet_length(\"RequestHash\") = 32"));
            entity.HasKey(receipt => new { receipt.AccountId, receipt.MutationId });
            entity.Property(receipt => receipt.RequestHash).HasColumnType("bytea").IsRequired();
            entity.Property(receipt => receipt.ResponseJson).HasColumnType("jsonb").IsRequired();
            entity.Property(receipt => receipt.CreatedAtUtc).IsRequired();
            entity.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(receipt => receipt.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountLibraryMigrationEntity>(entity =>
        {
            entity.ToTable("account_library_migrations", table =>
                table.HasCheckConstraint(
                    "CK_account_library_migrations_status",
                    "\"Status\" IN ('Pending', 'Complete', 'Failed')"));
            entity.HasKey(migration => new { migration.AccountId, migration.SourceRecordId });
            entity.Property(migration => migration.SourceRecordId).HasMaxLength(128).IsRequired();
            entity.Property(migration => migration.Status).HasMaxLength(16).IsRequired();
            entity.Property(migration => migration.UpdatedAtUtc).IsRequired();
            entity.HasOne<AccountEntity>()
                .WithMany()
                .HasForeignKey(migration => migration.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public sealed class AccountStorageDbContextFactory : IDesignTimeDbContextFactory<AccountStorageDbContext>
{
    public AccountStorageDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Accounts");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Set ConnectionStrings__Accounts before running EF design-time commands.");
        }

        var options = new DbContextOptionsBuilder<AccountStorageDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AccountStorageDbContext(options);
    }
}

internal sealed class AccountEntity
{
    public Guid Id { get; set; }

    public string NormalizedEmail { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }
}

internal sealed class OtpChallengeEntity
{
    public Guid Id { get; set; }

    public string NormalizedEmail { get; set; } = string.Empty;

    public byte[] CodeHash { get; set; } = [];

    public string Status { get; set; } = string.Empty;

    public int AttemptCount { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }

    public DateTimeOffset? DeliveryFailedAtUtc { get; set; }
}

internal sealed class AccountSessionEntity
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public Guid SourceChallengeId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }

    public DateTimeOffset? RevokedAtUtc { get; set; }
}

internal sealed class AccountLibraryEntity
{
    public Guid AccountId { get; set; }

    public string? ActiveImportedDeckId { get; set; }

    public long RevisionNumber { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }
}

internal sealed class AccountDeckEntity
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public string ImportedDeckId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = string.Empty;

    public long RevisionNumber { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }
}

internal sealed class AccountDeckRevisionEntity
{
    public Guid AccountDeckId { get; set; }

    public long RevisionNumber { get; set; }

    public string PayloadJson { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }
}

internal sealed class AccountDeckMutationReceiptEntity
{
    public Guid AccountId { get; set; }

    public Guid MutationId { get; set; }

    public byte[] RequestHash { get; set; } = [];

    public string ResponseJson { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }
}

internal sealed class AccountLibraryMigrationEntity
{
    public Guid AccountId { get; set; }

    public string SourceRecordId { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAtUtc { get; set; }
}
