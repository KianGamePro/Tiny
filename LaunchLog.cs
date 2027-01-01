using System.Runtime.InteropServices;
using System.Text;

namespace Tiny;

/// <summary>
/// One line when Tiny starts (before any UI is created) and one when a right-click job has run to its end
/// (finished, cancelled, or failed with an error shown to the user: Tiny itself started fine).
/// C:\ProgramData\Tiny\launch.log shows how Tiny was started (arguments, package identity, resource files),
/// which is what is needed to tell the classic menu, the Windows 11 menu and a normal start apart.
/// </summary>
internal static class LaunchLog
{
    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Tiny");

    public static void Started(string[] args)
    {
        try
        {
            var exeDir = AppContext.BaseDirectory;
            Write($"start pid={Environment.ProcessId} package={CurrentPackage()} cwd={Environment.CurrentDirectory} " +
                  $"resources.pri={File.Exists(Path.Combine(exeDir, "resources.pri"))} Tiny.pri={File.Exists(Path.Combine(exeDir, "Tiny.pri"))} " +
                  $"args={string.Join(' ', args)}");
        }
        catch { }
    }

    public static void Ok() => Write($"ok pid={Environment.ProcessId}");

    static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var file = Path.Combine(Dir, "launch.log");
            if (File.Exists(file) && new FileInfo(file).Length > 200_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:s}  {line}{Environment.NewLine}");
        }
        catch { }
    }

    static string CurrentPackage()
    {
        uint length = 0;
        var rc = GetCurrentPackageFullName(ref length, null);
        if (rc == 15700) return "(none)";            // APPMODEL_ERROR_NO_PACKAGE
        var name = new StringBuilder((int)length);
        rc = GetCurrentPackageFullName(ref length, name);
        return rc == 0 ? name.ToString() : $"(error {rc})";
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFullName(ref uint length, StringBuilder? name);
}
