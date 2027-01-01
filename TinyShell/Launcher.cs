using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TinyShell;

/// <summary>
/// Starts Tiny.exe from the context-menu handler and checks that it really started.
///
/// Why this is not just Process.Start: the handler runs inside the package that registers the Windows 11 menu.
/// A program started from inside a package can come up with that package's identity. A WinUI 3 app that has a
/// package identity looks for its resources in "resources.pri" (not "Tiny.pri") and in the package; when that
/// fails it dies with "Cannot locate resource from ms-appx:///Microsoft.UI.Xaml/Themes/themeresources.xaml".
/// Starting it from the legacy menu or from the app itself has no identity, which is why those worked.
/// Tiny now ships resources.pri as well, so it can start either way; the ways below are tried in order, and each
/// is confirmed (running after a moment, or Tiny's own "ok" line in launch.log) before the next one is tried.
/// </summary>
internal static class Launcher
{
    public static void Start(string exe, string switchName, string path)
    {
        if (!File.Exists(exe)) throw new FileNotFoundException("Tiny.exe not found", exe);

        var attempts = new (string Name, Func<int> Launch)[]
        {
            ("as a child of Explorer (like the classic menu)", () => StartAsChildOfExplorer(exe, switchName, path)),
            ("through the menu package (with package identity)", () => ActivateThroughPackage(switchName, path)),
            ("with a normal process start", () => StartNormally(exe, switchName, path)),
        };

        foreach (var (name, launch) in attempts)
        {
            try
            {
                var pid = launch();
                Log.Write($"  started {name}: pid {pid}");
                if (Confirm(pid)) { Log.Write("  confirmed: Tiny is running or finished OK"); return; }
                Log.Write($"  Tiny did not start properly {name}; trying the next way");
            }
            catch (Exception ex)
            {
                Log.Write($"  {name} failed: {ex.Message}");
            }
        }
        Log.Write("  every way of starting Tiny failed; see C:\\ProgramData\\Tiny\\launch.log and %LOCALAPPDATA%\\Tiny\\startup-errors.log");
    }

    // ---- confirmation ----

    static bool Confirm(int pid)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            if (TinyReportedOk(pid)) return true;
            if (!IsRunning(pid)) break;
            Thread.Sleep(150);
        }
        return IsRunning(pid) || TinyReportedOk(pid);
    }

    static bool IsRunning(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }

    // Tiny appends "ok pid=<n>" to launch.log when a right-click job finishes successfully.
    static bool TinyReportedOk(int pid)
    {
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Tiny", "launch.log");
            if (!File.Exists(file)) return false;
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            var tag = $"ok pid={pid}";
            string? line;
            while ((line = reader.ReadLine()) is not null)
                if (line.Contains(tag, StringComparison.Ordinal)) return true;
        }
        catch { }
        return false;
    }

    // ---- way 1: normal process start ----

    static int StartNormally(string exe, string switchName, string path)
    {
        var p = Process.Start(new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            ArgumentList = { switchName, path },
        }) ?? throw new InvalidOperationException("Process.Start returned nothing");
        using (p) return p.Id;
    }

    // ---- way 2: activate the package's application entry (the supported way to run with identity) ----

    static int ActivateThroughPackage(string switchName, string path)
    {
        uint length = 0;
        var rc = GetCurrentPackageFamilyName(ref length, null);
        if (rc == 15700) throw new InvalidOperationException("handler is not running inside the package");
        var family = new StringBuilder((int)length);
        rc = GetCurrentPackageFamilyName(ref length, family);
        if (rc != 0) throw new Win32Exception(rc, "GetCurrentPackageFamilyName");

        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        var hr = manager.ActivateApplication($"{family}!Tiny", $"{switchName} \"{path}\"", 0, out var pid);
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        return (int)pid;
    }

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationActivationManager
    {
        [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments, int options, out uint processId);
        [PreserveSig] int ActivateForFile(IntPtr appUserModelId, IntPtr itemArray, IntPtr verb, out uint processId);
        [PreserveSig] int ActivateForProtocol(IntPtr appUserModelId, IntPtr itemArray, out uint processId);
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    class ApplicationActivationManager { }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFamilyName(ref uint length, StringBuilder? name);

    // ---- way 3: start as a child of Explorer, which has no package identity ----

    static int StartAsChildOfExplorer(string exe, string switchName, string path)
    {
        using var me = Process.GetCurrentProcess();
        var explorer = Process.GetProcessesByName("explorer").FirstOrDefault(p => p.SessionId == me.SessionId)
                       ?? throw new InvalidOperationException("explorer.exe not found in this session");

        var hParent = OpenProcess(PROCESS_CREATE_PROCESS, false, explorer.Id);
        if (hParent == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcess(explorer)");

        IntPtr attributeList = IntPtr.Zero, parentBuffer = IntPtr.Zero;
        try
        {
            var size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);   // fails on purpose; returns the needed size
            attributeList = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attributeList, 1, 0, ref size))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "InitializeProcThreadAttributeList");

            parentBuffer = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(parentBuffer, hParent);
            if (!UpdateProcThreadAttribute(attributeList, 0, PROC_THREAD_ATTRIBUTE_PARENT_PROCESS, parentBuffer,
                    (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "UpdateProcThreadAttribute");

            var si = new STARTUPINFOEX { lpAttributeList = attributeList };
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();

            var commandLine = new StringBuilder($"\"{exe}\" {switchName} \"{path}\"");
            if (!CreateProcessW(exe, commandLine, IntPtr.Zero, IntPtr.Zero, false, EXTENDED_STARTUPINFO_PRESENT,
                    IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcess");

            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return pi.dwProcessId;
        }
        finally
        {
            if (attributeList != IntPtr.Zero) { DeleteProcThreadAttributeList(attributeList); Marshal.FreeHGlobal(attributeList); }
            if (parentBuffer != IntPtr.Zero) Marshal.FreeHGlobal(parentBuffer);
            CloseHandle(hParent);
        }
    }

    const uint PROCESS_CREATE_PROCESS = 0x0080;
    const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    static readonly IntPtr PROC_THREAD_ATTRIBUTE_PARENT_PROCESS = (IntPtr)0x00020000;

    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool InitializeProcThreadAttributeList(IntPtr list, int attributeCount, int flags, ref IntPtr size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size,
        IntPtr previousValue, IntPtr returnSize);

    [DllImport("kernel32.dll")]
    static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CreateProcessW(string applicationName, StringBuilder commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, bool inheritHandles, uint creationFlags, IntPtr environment, string? currentDirectory,
        ref STARTUPINFOEX startupInfo, out PROCESS_INFORMATION processInformation);
}
