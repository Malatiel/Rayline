using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Rayline;

internal static class WinInet
{
    private const uint PerConnection = 75, SettingsChanged = 39, RefreshSettings = 37;
    private const uint Flags = 1, ProxyServer = 2, FlagsUI = 10;

    // On x64 the DWORD / LPWSTR / FILETIME union is one pointer-sized slot.
    [StructLayout(LayoutKind.Sequential)]
    private struct Option
    {
        public uint Id;
        public nint Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OptionList
    {
        public int Size;
        public nint Connection;
        public int Count;
        public uint Error;
        public nint Options;
    }

    public static LanProxy Read()
    {
        // FLAGS_UI reflects the user's auto-detection choice. FLAGS is used to write it back.
        Option[] options = [new() { Id = ProxyServer }, new() { Id = FlagsUI }];
        try
        {
            Exchange(options, write: false);
            return new((uint)options[1].Value, Marshal.PtrToStringUni(options[0].Value) ?? "");
        }
        finally
        {
            if (options[0].Value != 0) GlobalFree(options[0].Value);
        }
    }

    public static void Write(LanProxy value)
    {
        nint server = Marshal.StringToHGlobalUni(value.Server);
        try
        {
            // Only the manual server and flags are in scope. Omit bypass and PAC options entirely.
            Exchange([new() { Id = ProxyServer, Value = server },
                      new() { Id = Flags, Value = (nint)value.Flags }], write: true);
        }
        finally { Marshal.FreeHGlobal(server); }
    }

    public static void Refresh()
    {
        if (!InternetSetOptionW(0, SettingsChanged, 0, 0) || !InternetSetOptionW(0, RefreshSettings, 0, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    private static void Exchange(Option[] options, bool write)
    {
        if (IntPtr.Size != 8) throw new PlatformNotSupportedException();
        var pin = GCHandle.Alloc(options, GCHandleType.Pinned);
        try
        {
            int size = Marshal.SizeOf<OptionList>();
            var list = new OptionList
            {
                Size = size,
                Connection = 0, // default LAN connection
                Count = options.Length,
                Error = 0,
                Options = pin.AddrOfPinnedObject()
            };
            bool success = write
                ? InternetSetOptionW(0, PerConnection, ref list, size)
                : InternetQueryOptionW(0, PerConnection, ref list, ref size);
            if (!success) throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        finally { pin.Free(); }
    }

    [DllImport("wininet.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool InternetQueryOptionW(nint handle, uint option, ref OptionList buffer, ref int length);

    [DllImport("wininet.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool InternetSetOptionW(nint handle, uint option, ref OptionList buffer, int length);

    [DllImport("wininet.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool InternetSetOptionW(nint handle, uint option, nint buffer, int length);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GlobalFree(nint memory);
}
