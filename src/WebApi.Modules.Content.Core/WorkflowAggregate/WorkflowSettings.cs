namespace soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;

/// <summary>
/// The tenant's workflow switch (one row per tenant; none means off). While <see cref="CommandsOnly"/> is on, a post of a
/// workflow run changes state only through the workflow commands, and the contents of such posts can be locked. It stays off
/// until the workflows that send those commands are installed.
/// </summary>
public sealed class WorkflowSettings : AggregateRoot<int>, ITenantOwned
{
    private WorkflowSettings() { } // EF Core

    public string TenantId { get; set; } = "";
    public bool CommandsOnly { get; private set; }
    public string UpdatedBy { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    public static WorkflowSettings Create(bool commandsOnly, string by, DateTimeOffset now)
    {
        var settings = new WorkflowSettings();
        settings.Set(commandsOnly, by, now);
        return settings;
    }

    public void Set(bool commandsOnly, string by, DateTimeOffset now)
    {
        CommandsOnly = commandsOnly;
        UpdatedBy = by;
        UpdatedAt = now;
        Version++;
    }
}
