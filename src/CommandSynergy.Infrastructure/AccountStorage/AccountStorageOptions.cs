namespace CommandSynergy.Infrastructure.AccountStorage;

/// <summary>
/// Provides the connection string used by the account-storage context factory.
/// </summary>
/// <remarks>
/// The web host requires a host, database, and username. Non-development environments must use TLS.
/// </remarks>
public sealed class AccountStorageOptions
{
    public string ConnectionString { get; set; } = string.Empty;
}
