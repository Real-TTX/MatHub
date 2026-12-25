namespace MatHub.Services.Clients;

/// <summary>The columns the list of clients can show besides the name and the state. The choice stands in the address (<c>cols=user,seen</c>), so a saved view keeps it.</summary>
public static class ClientColumns
{
    public static readonly IReadOnlyList<string> All =
    [
        "who", "cpu", "memory", "hint", "os", "build", "user", "assigned", "seen", "findings", "patches", "updates", "address", "domain", "model", "serial", "inventory", "location", "tags", "agent",
    ];

    public static readonly IReadOnlyList<string> Default = ["who", "cpu", "memory", "hint"];

    /// <summary>The chosen columns in their order; nothing known chosen: the usual ones.</summary>
    public static IReadOnlyList<string> Parse(IEnumerable<string?> values)
    {
        var chosen = values.SelectMany(v => (v ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(All.Contains).Distinct().ToList();
        return chosen.Count == 0 ? Default : chosen;
    }
}
