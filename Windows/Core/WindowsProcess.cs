using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Rayline;

internal static class WindowsProcess
{
    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on x64. All limits except the
    // basic LimitFlags field are zero. The job handle is never inherited.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct JobLimits
    {
        [FieldOffset(16)] public uint Flags;
    }

    public static SafeFileHandle CreateJob()
    {
        const int extendedLimitInformation = 9;
        const uint killOnClose = 0x2000;
        if (IntPtr.Size != 8) throw new PlatformNotSupportedException();
        var limits = new JobLimits { Flags = killOnClose };
        var job = CreateJobObjectW(0, 0);
        if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        if (SetInformationJobObject(job, extendedLimitInformation, ref limits, Marshal.SizeOf<JobLimits>()))
            return job;
        int error = Marshal.GetLastPInvokeError();
        job.Dispose();
        throw new Win32Exception(error);
    }

    public static void Attach(SafeFileHandle job, Process child)
    {
        if (AssignProcessToJobObject(job, child.SafeHandle)) return;
        int error = Marshal.GetLastPInvokeError();
        if (!child.HasExited) child.Kill();
        throw new Win32Exception(error);
    }

    public static bool IsReady(int pid, int port)
    {
        const uint insufficientBuffer = 122;
        const int ipv4 = 2, ownerPidListener = 3;
        int size = 0;
        byte[]? table = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint result = GetExtendedTcpTable(table, ref size, false, ipv4, ownerPidListener, 0);
            if (result == 0) return OwnsListener(table, pid, port);
            if (result != insufficientBuffer) throw new Win32Exception((int)result);
            table = new byte[size];
        }
        return false;
    }

    internal static bool OwnsListener(ReadOnlySpan<byte> table, int pid, int port)
    {
        // MIB_TCPROW_OWNER_PID has six DWORD fields. Only the address and
        // port are in network order. A successful TCP connect alone could
        // belong to another application already using this port.
        const int rowSize = 24;
        int count = BinaryPrimitives.ReadInt32LittleEndian(table);
        for (int i = 0; i < count; i++)
        {
            var row = table.Slice(4 + i * rowSize, rowSize);
            if (BinaryPrimitives.ReadUInt32BigEndian(row[4..]) == 0x7f000001 &&
                BinaryPrimitives.ReadUInt16BigEndian(row[8..]) == port &&
                BinaryPrimitives.ReadInt32LittleEndian(row[20..]) == pid)
                return true;
        }
        return false;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, nint name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits limits, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [DllImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetExtendedTcpTable([Out] byte[]? data, ref int size, bool sort,
                                                   int family, int tableClass, int reserved);
}
