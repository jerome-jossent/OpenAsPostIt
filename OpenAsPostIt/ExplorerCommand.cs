using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenAsPostIt;

// ----------------------------------------------------------------------
//  Commande du menu contextuel moderne de Windows 11 (IExplorerCommand),
//  exposée par l'exécutable lui-même comme serveur COM local.
// ----------------------------------------------------------------------

internal static class ComIds
{
    public const string CommandClsid = "6F2B8D41-3C5A-4E7B-9A10-5D8E2F7C1B93";
}

[ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItemArray
{
    void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppvOut);
    void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
    void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
    void GetAttributes(int attribFlags, uint sfgaoMask, out uint attribs);
    void GetCount(out uint count);
    void GetItemAt(uint index, out IShellItem item);
    void EnumItems(out IntPtr enumItems);
}

[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellItem
{
    void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    void GetParent(out IShellItem parent);
    void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    void GetAttributes(uint sfgaoMask, out uint attribs);
    void Compare(IShellItem other, uint hint, out int order);
}

[ComImport, Guid("A08CE4D0-FA25-44AB-B57C-C7B1C323E0B9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IExplorerCommand
{
    [PreserveSig] int GetTitle(IShellItemArray? items, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    [PreserveSig] int GetIcon(IShellItemArray? items, [MarshalAs(UnmanagedType.LPWStr)] out string? icon);
    [PreserveSig] int GetToolTip(IShellItemArray? items, [MarshalAs(UnmanagedType.LPWStr)] out string? tip);
    [PreserveSig] int GetCanonicalName(out Guid guid);
    [PreserveSig] int GetState(IShellItemArray? items, [MarshalAs(UnmanagedType.Bool)] bool okToBeSlow, out int state);
    [PreserveSig] int Invoke(IShellItemArray? items, IntPtr bindCtx);
    [PreserveSig] int GetFlags(out int flags);
    [PreserveSig] int EnumSubCommands(out IntPtr enumerator);
}

[ComImport, Guid("FC4801A3-2BA9-11CF-A229-00AA003D7352"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IObjectWithSite
{
    [PreserveSig] int SetSite([MarshalAs(UnmanagedType.IUnknown)] object? site);
    [PreserveSig] int GetSite(ref Guid riid, out IntPtr site);
}

[ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IClassFactory
{
    [PreserveSig] int CreateInstance(IntPtr outer, ref Guid riid, out IntPtr obj);
    [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool Lock);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class ExplorerCommand : IExplorerCommand, IObjectWithSite
{
    private const int S_OK = 0;
    private const int E_NOTIMPL = unchecked((int)0x80004001);
    private const int E_FAIL = unchecked((int)0x80004005);
    private const uint SIGDN_FILESYSPATH = 0x80058000;

    private object? _site;

    public int GetTitle(IShellItemArray? items, out string? name) { name = "Ouvrir en post-it"; return S_OK; }

    public int GetIcon(IShellItemArray? items, out string? icon)
    {
        icon = Environment.ProcessPath + ",0";
        return S_OK;
    }

    public int GetToolTip(IShellItemArray? items, out string? tip) { tip = null; return E_NOTIMPL; }
    public int GetCanonicalName(out Guid guid) { guid = new Guid(ComIds.CommandClsid); return S_OK; }
    public int GetState(IShellItemArray? items, bool okToBeSlow, out int state) { state = 0; /* ECS_ENABLED */ return S_OK; }
    public int GetFlags(out int flags) { flags = 0; /* ECF_DEFAULT */ return S_OK; }
    public int EnumSubCommands(out IntPtr enumerator) { enumerator = IntPtr.Zero; return E_NOTIMPL; }

    public int Invoke(IShellItemArray? items, IntPtr bindCtx)
    {
        ComServer.Touch();
        try
        {
            if (items == null) return S_OK;
            string exe = Environment.ProcessPath!;

            items.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                items.GetItemAt(i, out IShellItem item);
                item.GetDisplayName(SIGDN_FILESYSPATH, out string path);

                // Un processus par image : chaque post-it est indépendant
                var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
                psi.ArgumentList.Add(path);
                Process.Start(psi)?.Dispose();
            }
            return S_OK;
        }
        catch
        {
            return E_FAIL;
        }
    }

    public int SetSite(object? site) { _site = site; return S_OK; }

    public int GetSite(ref Guid riid, out IntPtr site)
    {
        site = IntPtr.Zero;
        if (_site == null) return E_FAIL;
        IntPtr unk = Marshal.GetIUnknownForObject(_site);
        try { return Marshal.QueryInterface(unk, ref riid, out site); }
        finally { Marshal.Release(unk); }
    }
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class CommandFactory : IClassFactory
{
    private const int CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);

    public int CreateInstance(IntPtr outer, ref Guid riid, out IntPtr obj)
    {
        obj = IntPtr.Zero;
        if (outer != IntPtr.Zero) return CLASS_E_NOAGGREGATION;

        ComServer.Touch();
        IntPtr unk = Marshal.GetIUnknownForObject(new ExplorerCommand());
        try { return Marshal.QueryInterface(unk, ref riid, out obj); }
        finally { Marshal.Release(unk); }
    }

    public int LockServer(bool Lock) => 0;
}

/// <summary>
/// Mode "-Embedding" : l'Explorateur lance l'exe pour obtenir la commande du menu.
/// Le processus s'arrête tout seul après une minute d'inactivité.
/// </summary>
internal static class ComServer
{
    private const uint CLSCTX_LOCAL_SERVER = 4;
    private const uint REGCLS_MULTIPLEUSE = 1;

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject(ref Guid clsid, IntPtr unk, uint context, uint flags, out uint cookie);

    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint cookie);

    private static System.Windows.Forms.Timer? _idle;

    public static void Touch()
    {
        if (_idle == null) return;
        _idle.Stop();
        _idle.Start();
    }

    public static void Run()
    {
        var clsid = new Guid(ComIds.CommandClsid);
        var factory = new CommandFactory();
        IntPtr unk = Marshal.GetComInterfaceForObject(factory, typeof(IClassFactory));

        int hr = CoRegisterClassObject(ref clsid, unk, CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE, out uint cookie);
        if (hr != 0)
        {
            Marshal.Release(unk);
            Marshal.ThrowExceptionForHR(hr);
        }

        var context = new ApplicationContext();
        _idle = new System.Windows.Forms.Timer { Interval = 60_000 };
        _idle.Tick += (_, _) => context.ExitThread();
        _idle.Start();

        Application.Run(context);

        CoRevokeClassObject(cookie);
        Marshal.Release(unk);
        GC.KeepAlive(factory);
    }
}
