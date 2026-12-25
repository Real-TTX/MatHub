using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using MatHub.Protocol;

namespace MatHub.Agent;

/// <summary>How busy the computer is: a look every 15 seconds, kept for one hour in memory. The server gets the latest with every call and the hour when somebody opens the page.</summary>
public sealed class LoadMeter : BackgroundService
{
    public const int Seconds = 15;
    private const int Points = 240;

    private readonly Queue<LoadInfo> _points = new();
    private readonly object _gate = new();
    private (long Idle, long Total) _cpu;
    private (long Bytes, long Ticks) _net;

    /// <summary>The average of the last minute; null: nothing measured yet.</summary>
    public LoadInfo? Now()
    {
        lock (_gate)
        {
            var last = _points.TakeLast(4).ToList();
            return last.Count == 0 ? null : new LoadInfo((int)Math.Round(last.Average(p => p.Cpu)), last[^1].Memory, (long)last.Average(p => p.Network));
        }
    }

    public LoadHistory History()
    {
        lock (_gate)
        {
            return new LoadHistory(Environment.ProcessorCount, (long)Memory().Total, Adapters().Select(a => a.Speed).DefaultIfEmpty(0).Max(), Seconds, [.. _points]);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _cpu = Cpu();
        _net = (Bytes(), Environment.TickCount64);
        // the first point soon: the page of a computer that just started shows something
        await Wait(2, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            Measure();
            await Wait(Seconds, stoppingToken);
        }
    }

    internal void Measure()
    {
        var cpu = Cpu();
        var total = cpu.Total - _cpu.Total;
        var busy = total <= 0 ? 0 : (int)Math.Clamp(Math.Round(100.0 * (total - (cpu.Idle - _cpu.Idle)) / total), 0, 100);
        var bytes = Bytes();
        var ticks = Environment.TickCount64;
        // an adapter that went away takes its bytes with it: no negative numbers
        var bits = ticks <= _net.Ticks ? 0 : Math.Max(0, bytes - _net.Bytes) * 8 * 1000 / (ticks - _net.Ticks);
        _cpu = cpu;
        _net = (bytes, ticks);
        lock (_gate)
        {
            _points.Enqueue(new LoadInfo(busy, Memory().Percent, bits));
            while (_points.Count > Points)
            {
                _points.Dequeue();
            }
        }
    }

    private static async Task Wait(int seconds, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), ct);
        }
        catch (OperationCanceledException)
        {
            // the service stops
        }
    }

    private static (long Idle, long Total) Cpu()
        // the time of the kernel includes the idle time
        => GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user) : default;

    private static (int Percent, ulong Total) Memory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? ((int)status.Load, status.TotalPhysical) : default;
    }

    /// <summary>The adapters that lead out of the computer (with a gateway): the switches of Docker, WSL and Hyper-V would count everything twice.</summary>
    private static IEnumerable<NetworkInterface> Adapters()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(a => a.OperationalStatus == OperationalStatus.Up && a.NetworkInterfaceType != NetworkInterfaceType.Loopback
                && a.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)));
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    private static long Bytes()
    {
        var sum = 0L;
        foreach (var a in Adapters())
        {
            try
            {
                var s = a.GetIPStatistics();
                sum += s.BytesReceived + s.BytesSent;
            }
            catch (NetworkInformationException)
            {
                // it went away just now
            }
        }

        return sum;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
