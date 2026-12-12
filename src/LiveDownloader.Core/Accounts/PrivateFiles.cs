using System.Security.AccessControl;
using System.Security.Principal;

namespace LiveDownloader.Core.Accounts;

internal static class PrivateFiles
{
    // All writable paths are derived from the application's own local profile.
    public static void EnsureFolder(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new UnauthorizedAccessException();
        var permissions = new DirectorySecurity();
        permissions.SetOwner(user);
        permissions.SetAccessRuleProtection(true, false);
        permissions.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
            AccessControlType.Allow));
        var folder = new DirectoryInfo(path);
        if (!folder.Exists)
        {
            var ancestor = folder.Parent;
            while (ancestor is { Exists: false }) ancestor = ancestor.Parent;
            if (ancestor == null) throw new UnauthorizedAccessException();
            CheckLocal(ancestor.FullName);
            folder.Create(permissions);
        }
        CheckLocal(path);
        var acl = folder.GetAccessControl();
        if (!acl.AreAccessRulesProtected || acl.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner ||
            !user.Equals(owner)) throw new UnauthorizedAccessException();
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow && !user.Equals(rule.IdentityReference))
                throw new UnauthorizedAccessException();
    }

    public static void CheckLocal(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path.AsSpan(2).Contains(':') ||
            !Path.IsPathFullyQualified(path) || new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new UnauthorizedAccessException();
        for (string? item = path; item != null; item = Path.GetDirectoryName(item))
            if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0) throw new UnauthorizedAccessException();
    }

    public static byte[] Read(string path, int limit)
    {
        CheckLocal(path);
        using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (reader.Length == 0 || reader.Length > limit) throw new InvalidDataException();
        var bytes = new byte[reader.Length];
        reader.ReadExactly(bytes);
        return bytes;
    }
}
