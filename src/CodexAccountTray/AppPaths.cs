using System.Security.AccessControl;
using System.Security.Principal;

namespace CodexAccountTray;

public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(WindowsUserProfile.LocalAppData(), "CodexAccountTray");
    }

    public string Root { get; }

    public string SharedCodexHome => Path.Combine(Root, "SharedCodexHome");

    public string Accounts => Path.Combine(Root, "Accounts");

    public string AccountFile(int number) => Path.Combine(Accounts, $"account-{number}.dat");

    public string LoginHome(int number) => Path.Combine(Root, "Login", number.ToString());

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        ProtectForCurrentUser(Root);
        Directory.CreateDirectory(SharedCodexHome);
        Directory.CreateDirectory(Accounts);
        Directory.CreateDirectory(Path.Combine(Root, "Login"));
    }

    /// <summary>
    /// Removes plaintext credentials that a crash left behind in temporary
    /// login and probe homes. Call once at startup, before any login or probe runs.
    /// </summary>
    public void RemoveOrphanedPlaintextCredentials()
    {
        TryDeleteChildDirectories(Path.Combine(Root, "Login"));
        string probes = Path.Combine(Root, "Probe");
        if (Directory.Exists(probes))
        {
            // Probe homes double as Codex caches; only the copied auth.json is sensitive.
            foreach (string probeHome in SafeEnumerateDirectories(probes))
            {
                TryDelete(() => File.Delete(Path.Combine(probeHome, "auth.json")));
            }
        }
        // Console wrappers from older versions are no longer used.
        TryDelete(() =>
        {
            string commands = Path.Combine(Root, "Commands");
            if (Directory.Exists(commands))
            {
                Directory.Delete(commands, recursive: true);
            }
        });
    }

    private static void TryDeleteChildDirectories(string parent)
    {
        foreach (string child in SafeEnumerateDirectories(parent))
        {
            TryDelete(() => Directory.Delete(child, recursive: true));
        }
    }

    private static string[] SafeEnumerateDirectories(string parent)
    {
        try
        {
            return Directory.Exists(parent) ? Directory.GetDirectories(parent) : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void ProtectForCurrentUser(string path)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User
            ?? throw new InvalidOperationException("Das aktuelle Windows-Konto konnte nicht bestimmt werden.");
        var inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            user, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).SetAccessControl(security);
    }
}
