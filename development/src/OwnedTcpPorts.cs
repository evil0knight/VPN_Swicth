using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace VpnDesk
{
    internal static class OwnedTcpPorts
    {
        [StructLayout(LayoutKind.Sequential)] private struct Row4 { public uint State, LocalAddress, LocalPort, RemoteAddress, RemotePort, Pid; }
        [StructLayout(LayoutKind.Sequential)] private struct Row6
        {
            public uint Local0, Local1, Local2, Local3, LocalScope, LocalPort;
            public uint Remote0, Remote1, Remote2, Remote3, RemoteScope, RemotePort, State, Pid;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Table4 { public uint Count; public Row4 First; }
        [StructLayout(LayoutKind.Sequential)] private struct Table6 { public uint Count; public Row6 First; }
        [DllImport("iphlpapi.dll", SetLastError=true)] private static extern uint GetExtendedTcpTable(IntPtr buffer, ref int size, bool order, int family, int tableClass, uint reserved);

        public static HashSet<int> ForProcesses(HashSet<int> pids)
        {
            var ports = new HashSet<int>();
            if (pids.Count == 0) return ports;
            Read(2, typeof(Row4), typeof(Table4), pids, ports);
            Read(23, typeof(Row6), typeof(Table6), pids, ports);
            return ports;
        }
        private static void Read(int family, Type rowType, Type tableType, HashSet<int> pids, HashSet<int> ports)
        {
            int size = 0;
            uint status = GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 3, 0);
            if (status == 50 && family == 23) return;
            if (status != 122 && status != 0) throw new Win32Exception((int)status);
            for (int retry = 0; retry < 3; retry++)
            {
                if (size < 4 || size > 16 * 1024 * 1024) throw new InvalidOperationException("TCP 端口表长度异常。");
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    int capacity = size;
                    status = GetExtendedTcpTable(buffer, ref size, false, family, 3, 0);
                    if (status == 122) continue;
                    if (status != 0) throw new Win32Exception((int)status);
                    int count = Marshal.ReadInt32(buffer), rowSize = Marshal.SizeOf(rowType), first = Marshal.OffsetOf(tableType, "First").ToInt32();
                    if (count < 0 || first + (long)count * rowSize > capacity) throw new InvalidOperationException("TCP 端口表内容异常。");
                    int pidOffset = Marshal.OffsetOf(rowType, "Pid").ToInt32(), portOffset = Marshal.OffsetOf(rowType, "LocalPort").ToInt32();
                    for (int i = 0; i < count; i++)
                    {
                        var row = IntPtr.Add(buffer, first + i * rowSize);
                        if (!pids.Contains(Marshal.ReadInt32(row, pidOffset))) continue;
                        int network = Marshal.ReadInt32(row, portOffset);
                        ports.Add(((network & 255) << 8) | ((network >> 8) & 255));
                    }
                    return;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            throw new InvalidOperationException("TCP 端口表持续变化，无法核实本地代理归属。");
        }
    }
}
