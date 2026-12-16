using System.Security.Cryptography;

namespace CodexAccountTray;

public enum AccountLoginState
{
    Missing,
    Available,
    Unreadable
}

public readonly record struct AccountSummary(string DisplayName, AccountLoginState State);

public sealed class AccountStore
{
    private readonly AppPaths _paths;

    public AccountStore(AppPaths paths)
    {
        _paths = paths;
        _paths.EnsureCreated();
    }

    /// <summary>Shared by every component that reads and writes back credentials.</summary>
    public CredentialLock CredentialLock { get; } = new();

    public bool IsLoggedIn(int accountNumber)
    {
        AccountLoginState state = TryReadStoredCredential(accountNumber, out byte[] auth);
        CryptographicOperations.ZeroMemory(auth);
        return state == AccountLoginState.Available;
    }

    public IReadOnlyList<int> AccountNumbers => Directory.Exists(_paths.Accounts)
        ? Directory.EnumerateFiles(_paths.Accounts, "account-*.dat")
            .Select(path => Path.GetFileNameWithoutExtension(path)["account-".Length..])
            .Select(value => int.TryParse(value, out int number) ? number : 0)
            .Where(number => number > 0)
            .Order()
            .ToArray()
        : [];

    public int NextAccountNumber() => AccountNumbers.DefaultIfEmpty(0).Max() + 1;

    public string DisplayName(int accountNumber) => DescribeAccount(accountNumber).DisplayName;

    public AccountSummary DescribeAccount(int accountNumber)
    {
        string fallback = $"Konto {accountNumber}";
        AccountLoginState state = TryReadStoredCredential(accountNumber, out byte[] auth);
        try
        {
            return new AccountSummary(
                state == AccountLoginState.Available ? AccountProfileReader.ReadName(auth) ?? fallback : fallback,
                state);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(auth);
        }
    }

    public int? FindByAuthFile(string authFile) => FindByAuthFile(authFile, matchWithoutAccountId: false);

    internal int? FindByAuthFile(string authFile, bool matchWithoutAccountId)
    {
        if (!File.Exists(authFile))
        {
            return null;
        }
        byte[] active = File.ReadAllBytes(authFile);
        try
        {
            string? activeId = AccountProfileReader.ReadAccountId(active);
            if (activeId is null && !matchWithoutAccountId)
            {
                return null;
            }
            foreach (int account in AccountNumbers)
            {
                if (TryReadStoredCredential(account, out byte[] stored) != AccountLoginState.Available)
                {
                    continue;
                }
                try
                {
                    if (activeId is not null ? AccountProfileReader.ReadAccountId(stored) == activeId
                        : CryptographicOperations.FixedTimeEquals(stored, active))
                    {
                        return account;
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(stored);
                }
            }
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(active);
        }
    }

    public void Save(int accountNumber, byte[] credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        string destination = PathFor(accountNumber);
        string temporary = $"{destination}.{Guid.NewGuid():N}.tmp";
        byte[] encrypted = CredentialVault.Protect(credential);
        try
        {
            File.WriteAllBytes(temporary, encrypted);
            File.Move(temporary, destination, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    public byte[] Load(int accountNumber)
    {
        byte[] encrypted = File.ReadAllBytes(PathFor(accountNumber));
        try
        {
            return CredentialVault.Unprotect(encrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
        }
    }

    private AccountLoginState TryReadStoredCredential(int accountNumber, out byte[] credential)
    {
        try
        {
            credential = Load(accountNumber);
            return AccountLoginState.Available;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            credential = [];
            return AccountLoginState.Missing;
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            // Treat this slot as unavailable, but retain the file for recovery.
            credential = [];
            return AccountLoginState.Unreadable;
        }
    }

    public void ImportAuthFile(int accountNumber, string authFile)
    {
        byte[] credential = File.ReadAllBytes(authFile);
        try
        {
            Save(accountNumber, credential);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(credential);
        }
    }

    public void Remove(int accountNumber)
    {
        string path = PathFor(accountNumber);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string PathFor(int accountNumber)
    {
        if (accountNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(accountNumber));
        }

        return _paths.AccountFile(accountNumber);
    }
}
