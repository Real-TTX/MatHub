using System.Collections.Concurrent;
using MatHub.Protocol;

namespace MatHub.Services.Agent;

/// <summary>
/// The open lines of the agents: every agent holds a call (<c>GET /api/agent/v1/wait</c>) the server answers when there is something to do. So a job starts at
/// once instead of at the next poll, and a person looks at a computer live. Only in memory (MatHub is one process); without a line the polls do the work.
/// </summary>
public static class AgentLine
{
    private sealed class Line
    {
        public readonly SemaphoreSlim Signal = new(0, 1);
        public readonly ConcurrentQueue<LiveRequest> Requests = new();
        public volatile bool Poll;
        public int Waiting;
        public long LastTicks;

        public void Wake()
        {
            try
            {
                Signal.Release();
            }
            catch (SemaphoreFullException)
            {
                // awake already
            }
        }
    }

    private sealed record Open(long ClientId, TaskCompletionSource<LiveAnswer> Done);

    private static readonly ConcurrentDictionary<long, Line> Lines = new();
    private static readonly ConcurrentDictionary<Guid, Open> Asked = new();

    /// <summary>The agent has its line open (or takes it up again right now).</summary>
    public static bool Connected(long clientId)
        => Lines.TryGetValue(clientId, out var line) && (Volatile.Read(ref line.Waiting) > 0 || DateTime.UtcNow.Ticks - Interlocked.Read(ref line.LastTicks) < TimeSpan.FromSeconds(10).Ticks);

    /// <summary>There is a job: the agents that are on the line poll now.</summary>
    public static void Wake(IEnumerable<long> clientIds)
    {
        foreach (var id in clientIds)
        {
            if (Lines.TryGetValue(id, out var line))
            {
                line.Poll = true;
                line.Wake();
            }
        }
    }

    /// <summary>The call of an agent: held until there is something or the time is over.</summary>
    public static async Task<WaitResponse> WaitAsync(long clientId, TimeSpan limit, CancellationToken ct)
    {
        var line = Lines.GetOrAdd(clientId, _ => new Line());
        Interlocked.Increment(ref line.Waiting);
        try
        {
            if (!line.Poll && line.Requests.IsEmpty)
            {
                await line.Signal.WaitAsync(limit, ct);
            }

            var poll = line.Poll;
            line.Poll = false;
            var requests = new List<LiveRequest>();
            while (line.Requests.TryDequeue(out var r))
            {
                // nobody waits for it any more
                if (Asked.ContainsKey(r.Id))
                {
                    requests.Add(r);
                }
            }

            return new WaitResponse { Poll = poll, Live = requests };
        }
        finally
        {
            Interlocked.Exchange(ref line.LastTicks, DateTime.UtcNow.Ticks);
            Interlocked.Decrement(ref line.Waiting);
        }
    }

    /// <summary>Asks the agent and waits for its answer; null: it is not on the line or did not answer in time.</summary>
    public static async Task<LiveAnswer?> AskAsync(long clientId, string kind, string? argument, TimeSpan limit, CancellationToken ct)
    {
        if (!Connected(clientId))
        {
            return null;
        }

        var request = new LiveRequest(Guid.NewGuid(), kind, argument);
        var open = new Open(clientId, new TaskCompletionSource<LiveAnswer>(TaskCreationOptions.RunContinuationsAsynchronously));
        Asked[request.Id] = open;
        try
        {
            var line = Lines[clientId];
            line.Requests.Enqueue(request);
            line.Wake();
            return await open.Done.Task.WaitAsync(limit, ct);
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            Asked.TryRemove(request.Id, out _);
        }
    }

    /// <summary>The answer of an agent; only the one that was asked may give it.</summary>
    public static bool Answer(long clientId, Guid id, LiveAnswer answer)
        => Asked.TryGetValue(id, out var open) && open.ClientId == clientId && open.Done.TrySetResult(answer);
}
