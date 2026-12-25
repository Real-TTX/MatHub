using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MatHub.Protocol;

namespace MatHub.Agent;

/// <summary>A program of a session as people know it: its name, how much memory all its processes take.</summary>
/// <param name="Process">The name of the process, to end it.</param>
public sealed record SessionProgram(string Name, string Process, long Memory, int Count);

/// <summary>
/// The sessions of this Windows through its own interface (wtsapi32): who is signed in at the computer or over a remote desktop, and what can be done with a session.
/// Works on every Windows, with and without the role of the remote desktop services.
/// </summary>
public static class Desktops
{
    private const int UserName = 5;
    private const int DomainName = 7;
    private const int ClientName = 10;
    private const int SessionInfoEx = 24;

    /// <summary>Everybody who is signed in, also the disconnected ones.</summary>
    public static IReadOnlyList<SessionInfo> List()
    {
        var memory = new Dictionary<int, long>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    memory[p.SessionId] = memory.GetValueOrDefault(p.SessionId) + p.WorkingSet64;
                }
                catch (InvalidOperationException)
                {
                    // it ended meanwhile
                }
            }
        }

        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var buffer, out var count))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            var found = new List<SessionInfo>();
            for (var i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<Row>(buffer + (i * Marshal.SizeOf<Row>()));
                var user = Text(row.Id, UserName);
                if (row.Id == 0 || user.Length == 0 || row.State is not (ConnectState.Active or ConnectState.Connected or ConnectState.Disconnected or ConnectState.Shadow))
                {
                    continue;
                }

                var domain = Text(row.Id, DomainName);
                var from = Text(row.Id, ClientName);
                var info = Info(row.Id);
                var active = row.State != ConnectState.Disconnected;
                found.Add(new SessionInfo
                {
                    Id = row.Id,
                    User = domain.Length == 0 ? user : domain + "\\" + user,
                    State = active ? SessionStates.Active : SessionStates.Disconnected,
                    Console = active && row.Id == WTSGetActiveConsoleSessionId(),
                    From = from.Length == 0 ? null : from,
                    Since = Time(info?.LogonTime),
                    Idle = info is { LastInputTime: > 0, CurrentTime: > 0 } t && t.CurrentTime > t.LastInputTime ? (int)Math.Min(100000, TimeSpan.FromTicks(t.CurrentTime - t.LastInputTime).TotalMinutes) : null,
                    Memory = memory.GetValueOrDefault(row.Id),
                });
            }

            return found.OrderBy(s => s.Id).ToList();
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    /// <summary>The programs of a session a person would name: not those of Windows itself.</summary>
    public static IReadOnlyList<SessionProgram> Programs(int session)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        var found = new Dictionary<string, (string Name, long Memory, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.SessionId != session || Sessions.ImageOf(p.Id) is not { } image || (image.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && !Known.Contains(p.ProcessName))
                        || image.Contains("\\WindowsApps\\MicrosoftWindows.", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var name = found.TryGetValue(p.ProcessName, out var same) ? same.Name : FileVersionInfo.GetVersionInfo(image).FileDescription?.Trim() is { Length: > 0 } d ? d : p.ProcessName;
                    found[p.ProcessName] = (name, same.Memory + p.WorkingSet64, same.Count + 1);
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    // it ended meanwhile, or its file cannot be read
                }
            }
        }

        return found.Select(x => new SessionProgram(x.Value.Name, x.Key, x.Value.Memory, x.Value.Count)).OrderByDescending(x => x.Memory).ToList();
    }

    /// <summary>Programs in the folder of Windows people open themselves.</summary>
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase) { "notepad", "mspaint", "mmc", "cmd", "powershell", "regedit", "Taskmgr", "mstsc", "calc" };

    public static void Do(SessionRequest request)
    {
        switch (request.Action)
        {
            case SessionActions.Message:
                var to = request.Id != 0 ? [request.Id] : List().Where(s => s.State == SessionStates.Active).Select(s => s.Id).ToList();
                if (to.Count == 0)
                {
                    throw new InvalidOperationException("nobody");
                }

                foreach (var id in to)
                {
                    Message(id, request.Text ?? string.Empty);
                }

                break;
            case SessionActions.Lock:
                Sessions.Start(Real(request.Id), System.IO.Path.Combine(Environment.SystemDirectory, "rundll32.exe"), "rundll32.exe user32.dll,LockWorkStation", Environment.SystemDirectory);
                break;
            case SessionActions.Disconnect:
                Check(WTSDisconnectSession(IntPtr.Zero, Real(request.Id), false));
                break;
            case SessionActions.SignOut:
                Check(WTSLogoffSession(IntPtr.Zero, Real(request.Id), false));
                break;
            case SessionActions.End:
                End(Real(request.Id), request.Text ?? string.Empty);
                break;
            default:
                throw new InvalidOperationException($"This agent ({AgentInfo.Version}) does not know \"{request.Action}\".");
        }
    }

    /// <summary>The session of the person at the computer itself, or null when nobody is there.</summary>
    public static int? AtComputer() => List().FirstOrDefault(s => s.Console)?.Id;

    /// <summary>The session has a person: session 0 is Windows itself.</summary>
    private static int Real(int id) => List().Any(s => s.Id == id) ? id : throw new InvalidOperationException("The session is not there any more.");

    private static void End(int session, string process)
    {
        var ended = 0;
        foreach (var p in Process.GetProcessesByName(process))
        {
            using (p)
            {
                if (p.SessionId == session)
                {
                    p.Kill();
                    ended++;
                }
            }
        }

        if (ended == 0)
        {
            throw new InvalidOperationException("The program does not run any more.");
        }
    }

    private static void Message(int session, string text)
    {
        // an information, on top of the other windows; nobody waits for the answer
        const int Style = 0x40 | 0x10000 | 0x40000;
        const string Title = "IT";
        Check(WTSSendMessage(IntPtr.Zero, session, Title, Title.Length * 2, text, text.Length * 2, Style, 0, out _, false));
    }

    private static void Check(bool ok)
    {
        if (!ok)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    private static DateTime? Time(long? fileTime) => fileTime is > 0 ? DateTime.FromFileTimeUtc(fileTime.Value) : null;

    private static string Text(int session, int what)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, what, out var buffer, out _))
        {
            return string.Empty;
        }

        try
        {
            return Marshal.PtrToStringUni(buffer) ?? string.Empty;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    private static Info24? Info(int session)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, SessionInfoEx, out var buffer, out var size))
        {
            return null;
        }

        try
        {
            return size >= Marshal.SizeOf<Info24>() ? Marshal.PtrToStructure<Info24>(buffer) : null;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    private enum ConnectState
    {
        Active,
        Connected,
        ConnectQuery,
        Shadow,
        Disconnected,
        Idle,
        Listen,
        Reset,
        Down,
        Init,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Row
    {
        public int Id;
        public IntPtr Name;
        public ConnectState State;
    }

    /// <summary>WTSINFOW of wtsapi32.h.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Info24
    {
        public ConnectState State;
        public int SessionId;
        public int IncomingBytes;
        public int OutgoingBytes;
        public int IncomingFrames;
        public int OutgoingFrames;
        public int IncomingCompressedBytes;
        public int OutgoingCompressedBytes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Station;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)]
        public string Domain;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 21)]
        public string User;

        public long ConnectTime;
        public long DisconnectTime;
        public long LastInputTime;
        public long LogonTime;
        public long CurrentTime;
    }

    [DllImport("kernel32.dll")]
    private static extern int WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true, EntryPoint = "WTSEnumerateSessionsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);

    [DllImport("wtsapi32.dll", SetLastError = true, EntryPoint = "WTSQuerySessionInformationW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int what, out IntPtr buffer, out int size);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr buffer);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSDisconnectSession(IntPtr server, int session, [MarshalAs(UnmanagedType.Bool)] bool wait);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSLogoffSession(IntPtr server, int session, [MarshalAs(UnmanagedType.Bool)] bool wait);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSSendMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSSendMessage(IntPtr server, int session, string title, int titleBytes, string text, int textBytes, int style, int timeout, out int answer, [MarshalAs(UnmanagedType.Bool)] bool wait);
}
