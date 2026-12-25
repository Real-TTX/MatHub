using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MatHub.Agent;

/// <summary>
/// The people who are signed in right now. The tray starts at every sign-in (the Run key); after the installation and after an update of the agent the service starts
/// it for those who are there already – as themselves, with their own rights. Without it a message would reach nobody until the next sign-in, and nobody could be
/// asked before a restart.
/// </summary>
public static class Sessions
{
    /// <summary>At the start of the installed service: trays of the version before an update end, and everybody who is signed in has one (a second one ends by itself).</summary>
    public static async Task StartTraysAsync(ILogger logger, CancellationToken ct)
    {
        if (AgentInfo.OwnDataDirectory || !string.Equals(Environment.ProcessPath, AgentInfo.InstalledExe, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            await EndOldTraysAsync(ct);
            foreach (var session in Desktops())
            {
                try
                {
                    Start(session, AgentInfo.InstalledExe, $"\"{AgentInfo.InstalledExe}\" tray", AgentInfo.InstallDirectory);
                }
                catch (Win32Exception ex)
                {
                    // somebody who signs out just now: their next sign-in starts it
                    logger.LogInformation("The tray of session {Session} was not started: {Message}", session, ex.Message);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("The trays could not be started: {Message}", ex.Message);
        }
    }

    /// <summary>The sessions with a desktop.</summary>
    private static List<int> Desktops()
    {
        var sessions = new List<int>();
        foreach (var p in Process.GetProcessesByName("explorer"))
        {
            using (p)
            {
                sessions.Add(p.SessionId);
            }
        }

        return sessions.Where(s => s != 0).Distinct().ToList();
    }

    /// <summary>An update renames the running file aside: a tray that still runs from it is of the version before. An open kiosk stays, the person works in it.</summary>
    private static async Task EndOldTraysAsync(CancellationToken ct)
    {
        var old = new List<int>();
        foreach (var p in Process.GetProcessesByName("mathub-agent"))
        {
            using (p)
            {
                if (p.Id != Environment.ProcessId && p.SessionId != 0 && ImageOf(p.Id) is { } image && !string.Equals(image, AgentInfo.InstalledExe, StringComparison.OrdinalIgnoreCase)
                    && image.StartsWith(AgentInfo.InstallDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    old.Add(p.Id);
                }
            }
        }

        if (old.Count == 0)
        {
            return;
        }

        var script = $"foreach ($p in Get-CimInstance Win32_Process -Filter \"Name like 'mathub-agent%'\") {{ if (@({string.Join(',', old)}) -contains $p.ProcessId -and $p.CommandLine -match '\\stray(\\s|$)') {{ Stop-Process -Id $p.ProcessId -Force }} }}";
        await PowerShell.RunAsync(script, TimeSpan.FromSeconds(60), ct);
    }

    public static string? ImageOf(int id)
    {
        const uint QueryLimitedInformation = 0x1000;
        var process = OpenProcess(QueryLimitedInformation, false, id);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var name = new StringBuilder(1024);
            var length = name.Capacity;
            return QueryFullProcessImageName(process, 0, name, ref length) ? name.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Starts a program in the session of a person with their token (the one without administrator rights where Windows splits it) and their environment.</summary>
    public static void Start(int session, string application, string command, string directory)
    {
        const uint UnicodeEnvironment = 0x400;
        const uint NoConsoleWindow = 0x08000000;
        if (!WTSQueryUserToken((uint)session, out var token))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        var environment = IntPtr.Zero;
        try
        {
            if (!CreateEnvironmentBlock(out environment, token, false))
            {
                environment = IntPtr.Zero;
            }

            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = @"winsta0\default" };
            if (!CreateProcessAsUser(token, application, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero, false, NoConsoleWindow | (environment == IntPtr.Zero ? 0 : UnicodeEnvironment), environment,
                    directory, ref startup, out var started))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            CloseHandle(started.Process);
            CloseHandle(started.Thread);
        }
        finally
        {
            if (environment != IntPtr.Zero)
            {
                DestroyEnvironmentBlock(environment);
            }

            CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X;
        public int Y;
        public int XSize;
        public int YSize;
        public int XCountChars;
        public int YCountChars;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2Size;
        public IntPtr Reserved2;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateProcessAsUserW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUser(IntPtr token, string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation started);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
