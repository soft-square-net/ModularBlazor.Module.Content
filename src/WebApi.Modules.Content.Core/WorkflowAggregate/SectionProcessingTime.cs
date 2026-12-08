using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.Common;

namespace soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;

/// <summary>
/// How long a section (an Organization unit) of a press gets for a task, in place of the press's own time. Content keeps it,
/// keyed by press and unit; Organization knows nothing of it.
/// </summary>
public sealed class SectionProcessingTime : AggregateRoot<int>, ITenantOwned
{
    private SectionProcessingTime() { } // EF Core

    public string TenantId { get; set; } = "";
    public string PressId { get; private set; } = "";
    public Guid UnitId { get; private set; }
    public int Minutes { get; private set; }
    public string UpdatedBy { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }

    public static SectionProcessingTime Create(string pressId, Guid unitId, int minutes, string by, DateTimeOffset now)
    {
        var time = new SectionProcessingTime
        {
            PressId = Slugs.Require(pressId, "press"),
            UnitId = unitId != Guid.Empty ? unitId : throw new DomainException(Texts.T("A section's processing time needs a unit."))
        };
        time.Set(minutes, by, now);
        return time;
    }

    public void Set(int minutes, string by, DateTimeOffset now)
    {
        Minutes = ProcessingTimeRules.Require(minutes)!.Value;
        UpdatedBy = by;
        UpdatedAt = now;
    }
}
