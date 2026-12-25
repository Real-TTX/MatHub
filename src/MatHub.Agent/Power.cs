using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using MatHub.Protocol;

namespace MatHub.Agent;

/// <summary>Sleep, and waking up other computers of the same network (this one sends for the one that is off). Restart and shutdown are jobs.</summary>
public static class Power
{
    /// <summary>Sleeps two seconds from now: the answer has to reach the server first.</summary>
    public static void Sleep()
    {
        Allow("SeShutdownPrivilege");
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            SetSuspendState(false, false, false);
        });
    }

    /// <summary>The magic packet: six times FF, then sixteen times the address of the adapter.</summary>
    public static byte[] Packet(string mac)
    {
        var address = Convert.FromHexString(new string(mac.Where(Uri.IsHexDigit).ToArray()));
        if (address.Length != 6)
        {
            throw new FormatException($"\"{mac}\" is no MAC address.");
        }

        return [.. Enumerable.Repeat((byte)0xFF, 6), .. Enumerable.Repeat(address, 16).SelectMany(a => a)];
    }

    /// <summary>The address everybody in a network hears: 10.10.8.0/24 -> 10.10.8.255.</summary>
    public static IPAddress Broadcast(string network)
    {
        var parsed = IPNetwork.Parse(network);
        var bytes = parsed.BaseAddress.GetAddressBytes();
        if (bytes.Length != 4)
        {
            throw new FormatException($"\"{network}\" is no IPv4 network.");
        }

        var host = parsed.PrefixLength >= 32 ? 0u : uint.MaxValue >> parsed.PrefixLength;
        var all = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes) | host;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, all);
        return new IPAddress(bytes);
    }

    public static async Task WakeAsync(WakeRequest request, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        var targets = request.Networks.Select(Broadcast).Append(IPAddress.Broadcast).Distinct().ToList();
        // three times: a packet nobody confirms may get lost
        for (var round = 0; round < 3; round++)
        {
            foreach (var packet in request.Addresses.Select(Packet))
            {
                foreach (var target in targets)
                {
                    await udp.SendAsync(packet, new IPEndPoint(target, 9), ct);
                }
            }

            await Task.Delay(200, ct);
        }
    }

    /// <summary>Switches a right on that the account has but Windows gives only when it is asked for.</summary>
    private static void Allow(string privilege)
    {
        const uint AdjustPrivileges = 0x20;
        const uint Query = 0x8;
        if (!OpenProcessToken(GetCurrentProcess(), AdjustPrivileges | Query, out var token))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            var one = new Privileges { Count = 1, Attributes = 2 };
            if (!LookupPrivilegeValue(null, privilege, out one.Id) || !AdjustTokenPrivileges(token, false, ref one, 0, IntPtr.Zero, IntPtr.Zero) || Marshal.GetLastPInvokeError() != 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Privileges
    {
        public int Count;
        public long Id;
        public int Attributes;
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool noWakeEvents);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "LookupPrivilegeValueW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long id);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool disableAll, ref Privileges privileges, int length, IntPtr before, IntPtr beforeLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
