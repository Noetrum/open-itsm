using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Noetrum.Connectors.Agent;

/// <summary>
/// The directory with the agent's keys and settings, which only administrators may touch. The agent runs with full rights, so settings
/// that someone else could write would let them send its keys elsewhere.
/// </summary>
internal sealed class StateDirectory(string path)
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly string _path = Path.GetFullPath(path);

    public string SettingsPath => Path.Combine(_path, "settings.json");

    public string EnrolmentKeyPath => Path.Combine(_path, "enrolment-key");

    public string StatePath => Path.Combine(_path, "agent.json");

    /// <summary>Whether it exists and nobody but administrators, or the user running this, can have put something in it.</summary>
    public bool IsSafeToRead()
    {
        var directory = new DirectoryInfo(_path);
        if (!directory.Exists)
        {
            return false;
        }

        return OperatingSystem.IsWindows()
            ? IsProtected(directory)
            : directory.LinkTarget is null && (directory.UnixFileMode & ~OwnerOnly) == 0;
    }

    /// <summary>Makes it, or refuses one that others could have prepared.</summary>
    public void Prepare()
    {
        if (!Directory.Exists(_path))
        {
            if (OperatingSystem.IsWindows())
            {
                FileSystemAclExtensions.CreateDirectory(AdministratorsOnly(), _path);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                Directory.CreateDirectory(_path, OwnerOnly);
            }
        }

        if (!IsSafeToRead())
        {
            throw new InvalidOperationException(
                $"{_path} can be read or changed by others than administrators. Look at what's in it, then delete it and configure the agent again.");
        }
    }

    /// <summary>Replaces a file as a whole, so a crash halfway leaves the old one. It never is readable by others, not even briefly.</summary>
    public static async Task WriteAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var temporary = $"{path}.tmp";
        File.Delete(temporary);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using (var file = new FileStream(temporary, options))
        {
            await file.WriteAsync(content, cancellationToken);

            // To the disk, since losing a key to a power cut would lock the device out.
            file.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier[] Administrators() =>
        [new(WellKnownSidType.LocalSystemSid, null), new(WellKnownSidType.BuiltinAdministratorsSid, null)];

    /// <summary>Without inheriting, since everyone may create files under ProgramData.</summary>
    [SupportedOSPlatform("windows")]
    private static DirectorySecurity AdministratorsOnly()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(Administrators()[1]);
        foreach (var administrator in Administrators())
        {
            security.AddAccessRule(new FileSystemAccessRule(
                administrator, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }

        return security;
    }

    [SupportedOSPlatform("windows")]
    private static bool IsProtected(DirectoryInfo directory)
    {
        if (directory.LinkTarget is not null)
        {
            return false;
        }

        var security = directory.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        var administrators = Administrators();
        return security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && administrators.Contains(owner)
            && security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .All(r => r.AccessControlType == AccessControlType.Deny || administrators.Contains(r.IdentityReference));
    }
}
