using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Tiny.ShellExtension;

[ComVisible(true)]
[Guid("A08CE4D0-FA25-44AB-B57C-C7B1C323E0B9")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IExplorerCommand
{
    [PreserveSig] int GetTitle(IntPtr items, out IntPtr title);
    [PreserveSig] int GetIcon(IntPtr items, out IntPtr icon);
    [PreserveSig] int GetToolTip(IntPtr items, out IntPtr tooltip);
    [PreserveSig] int GetCanonicalName(out Guid canonicalName);
    [PreserveSig] int GetState(IntPtr items, int okToBeSlow, out int state);
    [PreserveSig] int Invoke(IntPtr items, IntPtr bindContext);
    [PreserveSig] int GetFlags(out uint flags);
    [PreserveSig] int EnumSubCommands(out IntPtr commands);
}

public abstract class TinyCommandBase : IExplorerCommand
{
    const int S_OK = 0;
    const int E_NOTIMPL = unchecked((int)0x80004001);
    const int ECS_HIDDEN = 2;
    const int ECS_ENABLED = 0;
    const uint ECF_DEFAULT = 0;
    const int SIGDN_FILESYSPATH = unchecked((int)0x80058000);

    protected abstract string Label { get; }
    protected abstract bool Accepts(string path);
    protected abstract string Argument { get; }

    public int GetTitle(IntPtr items, out IntPtr title) => Allocate(Label, out title);

    public int GetIcon(IntPtr items, out IntPtr icon)
    {
        var exe = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "Tiny.exe");
        return Allocate($"{exe},0", out icon);
    }

    public int GetToolTip(IntPtr items, out IntPtr tooltip)
    {
        tooltip = IntPtr.Zero;
        return E_NOTIMPL;
    }

    public int GetCanonicalName(out Guid canonicalName)
    {
        canonicalName = Guid.Empty;
        return S_OK;
    }

    public int GetState(IntPtr items, int okToBeSlow, out int state)
    {
        state = ECS_HIDDEN;
        try
        {
            var path = GetSinglePath(items);
            if (path is not null && Accepts(path)) state = ECS_ENABLED;
        }
        catch { }
        return S_OK;
    }

    public int Invoke(IntPtr items, IntPtr bindContext)
    {
        try
        {
            var path = GetSinglePath(items);
            if (path is null || !Accepts(path)) return E_NOTIMPL;
            var exe = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "Tiny.exe");
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(Argument);
            start.ArgumentList.Add(path);
            Process.Start(start);
            return S_OK;
        }
        catch { return E_NOTIMPL; }
    }

    public int GetFlags(out uint flags)
    {
        flags = ECF_DEFAULT;
        return S_OK;
    }

    public int EnumSubCommands(out IntPtr commands)
    {
        commands = IntPtr.Zero;
        return E_NOTIMPL;
    }

    static int Allocate(string value, out IntPtr ptr)
    {
        ptr = Marshal.StringToCoTaskMemUni(value);
        return S_OK;
    }

    static string? GetSinglePath(IntPtr items)
    {
        if (items == IntPtr.Zero) return null;
        var array = (IShellItemArrayNative)Marshal.GetObjectForIUnknown(items);
        try
        {
            array.GetCount(out uint count);
            if (count != 1) return null;
            array.GetItemAt(0, out var item);
            try
            {
                item.GetDisplayName(SIGDN_FILESYSPATH, out var displayName);
                try { return Marshal.PtrToStringUni(displayName); }
                finally { Marshal.FreeCoTaskMem(displayName); }
            }
            finally { if (Marshal.IsComObject(item)) Marshal.ReleaseComObject(item); }
        }
        finally { if (Marshal.IsComObject(array)) Marshal.ReleaseComObject(array); }
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArrayNative
    {
        void BindToHandler(IntPtr bindContext, ref Guid handlerId, ref Guid interfaceId, out IntPtr result);
        void GetPropertyStore(int flags, ref Guid interfaceId, out IntPtr result);
        void GetPropertyDescriptionList(IntPtr keyType, ref Guid interfaceId, out IntPtr result);
        void GetAttributes(int attributeFlags, uint mask, out uint attributes);
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItemNative item);
        void EnumItems(out IntPtr enumerator);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemNative
    {
        void BindToHandler(IntPtr bindContext, ref Guid handlerId, ref Guid interfaceId, out IntPtr result);
        void GetParent(out IntPtr parent);
        void GetDisplayName(int displayNameType, out IntPtr name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItemNative other, uint hint, out int order);
    }
}

[ComVisible(true), Guid("DD1473C6-701D-4C04-8BAA-2E967C76DF01"), ClassInterface(ClassInterfaceType.None)]
public sealed class TinyCompressCommand : TinyCommandBase
{
    protected override string Label => "Compress to Tiny";
    protected override string Argument => "--compress";
    protected override bool Accepts(string path) => !path.EndsWith(TinyFileExtension, StringComparison.OrdinalIgnoreCase);
    const string TinyFileExtension = ".tiny";
}

[ComVisible(true), Guid("DD1473C6-701D-4C04-8BAA-2E967C76DF02"), ClassInterface(ClassInterfaceType.None)]
public sealed class TinyExtractCommand : TinyCommandBase
{
    protected override string Label => "Restore original";
    protected override string Argument => "--extract";
    protected override bool Accepts(string path) => path.EndsWith(".tiny", StringComparison.OrdinalIgnoreCase);
}
