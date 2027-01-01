using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TinyShell;

// Minimal declarations of the shell interfaces we use. Vtable order matters, so every method is listed.

[ComImport, ComVisible(true), Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),
 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItem
{
    [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetParent(out IShellItem ppsi);
    [PreserveSig] int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
    [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
    [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
}

[ComImport, ComVisible(true), Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"),
 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItemArray
{
    [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppvOut);
    [PreserveSig] int GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
    [PreserveSig] int GetAttributes(int attribFlags, uint sfgaoMask, out uint psfgaoAttribs);
    [PreserveSig] int GetCount(out uint pdwNumItems);
    [PreserveSig] int GetItemAt(uint dwIndex, out IShellItem ppsi);
    [PreserveSig] int EnumItems(out IntPtr ppenumShellItems);
}

[ComVisible(true), Guid("A08CE4D0-FA25-44AB-B57C-C7B1C323E0B9"),
 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IExplorerCommand
{
    [PreserveSig] int GetTitle(IShellItemArray? items, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int GetIcon(IShellItemArray? items, [MarshalAs(UnmanagedType.LPWStr)] out string icon);
    [PreserveSig] int GetToolTip(IShellItemArray? items, [MarshalAs(UnmanagedType.LPWStr)] out string tip);
    [PreserveSig] int GetCanonicalName(out Guid guid);
    [PreserveSig] int GetState(IShellItemArray? items, [MarshalAs(UnmanagedType.Bool)] bool okToBeSlow, out uint state);
    [PreserveSig] int Invoke(IShellItemArray? items, IntPtr bindCtx);
    [PreserveSig] int GetFlags(out uint flags);
    [PreserveSig] int EnumSubCommands(out IntPtr enumCommands);
}

/// <summary>
/// The one Windows 11 menu entry. Windows 11 puts a package that declares more than one verb into a flyout named
/// after the app ("Tiny > Restore original"), but a package with a single verb gets a plain top-level entry.
/// So there is exactly one command, and it decides what to show from the selected file:
///   a .tiny file  -> "Restore original"   (Tiny.exe --extract)
///   any other file -> "Compress to Tiny"  (Tiny.exe --compress)
/// Tiny handles one file at a time, so the command is hidden for several selected files and for folders.
/// </summary>
[ComVisible(true), Guid("5055c6a5-be78-4b9b-bc3c-076020cd5f47"), ClassInterface(ClassInterfaceType.None)]
public sealed class TinyCommand : IExplorerCommand
{
    static TinyCommand()
    {
        Log.Write($"handler loaded: pid {Environment.ProcessId}, package {Log.CurrentPackage()}, dll {typeof(TinyCommand).Assembly.Location}");
    }

    const int S_OK = 0;
    const int E_NOTIMPL = unchecked((int)0x80004001);
    const int E_FAIL = unchecked((int)0x80004005);
    const uint SIGDN_FILESYSPATH = 0x80058000;
    const uint SFGAO_FOLDER = 0x20000000;
    const uint ECS_ENABLED = 0, ECS_HIDDEN = 2;

    // TinyShell.dll lives in <app>\Shell and Tiny.exe in <app>.
    static string ExePath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(typeof(TinyCommand).Assembly.Location)!, "..", "Tiny.exe"));

    static bool IsTiny(string path) => path.EndsWith(".tiny", StringComparison.OrdinalIgnoreCase);

    static string? GetSinglePath(IShellItemArray? items) => TryGetSinglePath(items, out var path, out _) ? path : null;

    static bool TryGetSinglePath(IShellItemArray? items, out string? path, out string reason)
    {
        path = null;
        if (items is null) { reason = "no item array"; return false; }
        var hr = items.GetCount(out var count);
        if (hr != 0 || count != 1) { reason = $"selection count {count} (hr 0x{hr:X8}); Tiny handles one file at a time"; return false; }
        hr = items.GetItemAt(0, out var item);
        if (hr != 0) { reason = $"GetItemAt failed (hr 0x{hr:X8})"; return false; }
        if (item.GetAttributes(SFGAO_FOLDER, out var attr) == 0 && (attr & SFGAO_FOLDER) != 0) { reason = "item is a folder"; return false; }
        hr = item.GetDisplayName(SIGDN_FILESYSPATH, out var name);
        if (hr != 0 || string.IsNullOrEmpty(name)) { reason = $"no file-system path (hr 0x{hr:X8})"; return false; }
        path = name; reason = "";
        return true;
    }

    public int GetTitle(IShellItemArray? items, out string name)
    {
        try { var path = GetSinglePath(items); name = path is not null && IsTiny(path) ? "Restore original" : "Compress to Tiny"; }
        catch { name = "Compress to Tiny"; }
        return S_OK;
    }

    public int GetIcon(IShellItemArray? items, out string icon) { icon = ExePath + ",0"; return S_OK; }
    public int GetToolTip(IShellItemArray? items, out string tip) { tip = null!; return E_NOTIMPL; }
    public int GetCanonicalName(out Guid guid) { guid = typeof(TinyCommand).GUID; return S_OK; }

    public int GetState(IShellItemArray? items, bool okToBeSlow, out uint state)
    {
        try { state = GetSinglePath(items) is not null ? ECS_ENABLED : ECS_HIDDEN; }
        catch { state = ECS_HIDDEN; }
        return S_OK;
    }

    public int Invoke(IShellItemArray? items, IntPtr bindCtx)
    {
        try
        {
            if (!TryGetSinglePath(items, out var path, out var reason) || path is null)
            {
                Log.Write("Invoke: nothing to do: " + reason);
                return S_OK;
            }
            var switchName = IsTiny(path) ? "--extract" : "--compress";
            Log.Write($"Invoke {switchName}");
            Log.Write("  file: " + path);
            Launcher.Start(ExePath, switchName, path);
            return S_OK;
        }
        catch (Exception ex)
        {
            Log.Write("  Invoke failed: " + ex);
            return E_FAIL;
        }
    }

    public int GetFlags(out uint flags) { flags = 0; return S_OK; }   // ECF_DEFAULT
    public int EnumSubCommands(out IntPtr enumCommands) { enumCommands = IntPtr.Zero; return E_NOTIMPL; }
}
