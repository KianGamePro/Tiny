using System.Runtime.InteropServices;
using System.Text;

namespace TinyShell;

/// <summary>
/// Tiny log so "I clicked it and nothing happened" can be diagnosed.
/// Written to C:\ProgramData\Tiny\shell-handler.log (not %LOCALAPPDATA%, which packaged processes may redirect).
/// </summary>
internal static class Log
{
    static readonly object Gate = new();
    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Tiny");
    public static string FilePath => Path.Combine(Dir, "shell-handler.log");

    /// <summary>Full name of the package this process runs in, or "(none)".</summary>
    public static string CurrentPackage()
    {
        try
        {
            uint length = 0;
            var rc = GetCurrentPackageFullName(ref length, null);
            if (rc == 15700) return "(none)";                     // APPMODEL_ERROR_NO_PACKAGE
            var name = new StringBuilder((int)length);
            rc = GetCurrentPackageFullName(ref length, name);
            return rc == 0 ? name.ToString() : $"(error {rc})";
        }
        catch (Exception ex) { return "(" + ex.Message + ")"; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, StringBuilder? packageFullName);

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                var file = FilePath;
                if (File.Exists(file) && new FileInfo(file).Length > 200_000) File.Delete(file);
                File.AppendAllText(file, $"{DateTime.Now:s}  {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
