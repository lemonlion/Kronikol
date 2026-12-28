using System.Security.AccessControl;
using System.Security.Principal;

namespace Kronikol.Tests;

/// <summary>
/// A folder that is there, and in which this process may make nothing, until it is disposed: by an access rule on Windows,
/// where a folder's read-only mark stops nobody, and by its mode elsewhere. Root writes in it all the same, so
/// <see cref="Refuses"/> says whether it worked.
/// </summary>
internal sealed class UnwritableFolder : IDisposable
{
    private readonly string _path;
    private readonly Action _open;

    private UnwritableFolder(string path, Action open) => (_path, _open) = (path, open);

    public bool Refuses { get; private init; }

    public static UnwritableFolder Make(string path)
    {
        Directory.CreateDirectory(path);
        Action open;
        if (OperatingSystem.IsWindows())
        {
            var folder = new DirectoryInfo(path);
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateDirectories | FileSystemRights.CreateFiles, AccessControlType.Deny);
            void Change(Action<DirectorySecurity> change)
            {
                var security = folder.GetAccessControl(AccessControlSections.Access);
                change(security);
                folder.SetAccessControl(security);
            }
            Change(security => security.AddAccessRule(rule));
            open = () => Change(security => security.RemoveAccessRule(rule));
        }
        else
        {
            var mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            open = () => File.SetUnixFileMode(path, mode);
        }

        return new UnwritableFolder(path, open) { Refuses = !CanWrite(path) };
    }

    public void Dispose()
    {
        if (Directory.Exists(_path))
            _open();
    }

    private static bool CanWrite(string path)
    {
        var probe = Path.Combine(path, "probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
