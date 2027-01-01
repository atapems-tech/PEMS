using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace PEMS.Web.Security;

/// <summary>A file that only the administrators of the server and the account of the program may read.</summary>
public static class PrivateFile
{
    /// <summary>Written beside its place and then moved there, so a reader never finds half of it.</summary>
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var made = path + ".new";
        File.Delete(made);
        using (var file = Create(made)) file.Write(Encoding.UTF8.GetBytes(text));
        File.Move(made, path, overwrite: true);
    }

    /// <summary>A new file to write; there must be none of this name.</summary>
    public static FileStream Create(string path) => OperatingSystem.IsWindows() ? ForAdministrators(path) : ForOwner(path);

    [SupportedOSPlatform("windows")]
    private static FileStream ForAdministrators(string path)
    {
        using var program = WindowsIdentity.GetCurrent();
        var rights = new FileSecurity();
        rights.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in new[] { new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), program.User! })
            rights.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl, AccessControlType.Allow));
        return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, rights);
    }

    [UnsupportedOSPlatform("windows")]
    private static FileStream ForOwner(string path) => new(path, new FileStreamOptions
    {
        Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
    });
}
