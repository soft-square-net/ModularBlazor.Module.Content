namespace soft.square.net.WebApi.Modules.Content.Core.MigrationAggregate;

/// <summary>
/// One run of a field-version migration over a tenant (proposal #22; table <c>field_migration_runs</c>): which field, up
/// to which version, how far it got and what it found. A run that stops half way (a crash, a timeout) stays
/// <see cref="Running"/> with its place (<see cref="Phase"/>, <see cref="ContentsDone"/>, <see cref="LastPostId"/>), and the
/// next start of the same migration goes on from there, adding to its counts. Running it again after it completed is
/// harmless: a migrated value is at the new version, so nothing moves twice.
/// </summary>
public sealed class FieldMigrationRun : EntityBase<int>, ITenantOwned
{
    public const string Running = "running", Completed = "completed", Stopped = "stopped";
    public const string ContentsPhase = "contents", PostsPhase = "posts";
    public const int FieldLength = 128;
    public const int MaxWarnings = 100;
    public const int ReasonLength = 1000;

    private FieldMigrationRun() { } // EF Core

    public static FieldMigrationRun Start(string field, int toVersion, string by, DateTimeOffset now) => new()
    {
        FieldKey = field,
        ToVersion = toVersion,
        StartedBy = by,
        StartedAt = now,
        State = Running,
        Phase = ContentsPhase
    };

    public string TenantId { get; set; } = "";
    public string FieldKey { get; private set; } = "";
    /// <summary>The newest version of the field the run moves values to (as far as the published specs go).</summary>
    public int ToVersion { get; private set; }
    /// <summary><see cref="Running"/>, <see cref="Completed"/> or <see cref="Stopped"/> (the dry run found problems).</summary>
    public string State { get; private set; } = Running;
    public string StartedBy { get; private set; } = "";
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    /// <summary>Why it stopped (<see cref="Stopped"/>), in English; the dry-run report says more.</summary>
    public string? Reason { get; private set; }

    /// <summary><see cref="ContentsPhase"/> (the shared contents first), then <see cref="PostsPhase"/>.</summary>
    public string Phase { get; private set; } = ContentsPhase;
    /// <summary>How many contents (in id order) the run went through.</summary>
    public int ContentsDone { get; private set; }
    /// <summary>The last post (id order) the run went through.</summary>
    public int LastPostId { get; private set; }

    public int ContentsScanned { get; private set; }
    public int ContentsChanged { get; private set; }
    public int PostsScanned { get; private set; }
    public int PostsChanged { get; private set; }
    /// <summary>Every warning found; only the first <see cref="MaxWarnings"/> are kept in <see cref="WarningsJson"/>.</summary>
    public int WarningCount { get; private set; }
    /// <summary>The first warnings, as the use cases' problem list (JSON).</summary>
    public string WarningsJson { get; private set; } = "[]";
    /// <summary>The dry run the run started with (the use cases' report, JSON), or null.</summary>
    public string? DryRunJson { get; private set; }
    public int Version { get; private set; }

    public void NoteDryRun(string json)
    {
        DryRunJson = json;
        Version++;
    }

    public void Stop(string reason, DateTimeOffset now)
    {
        State = Stopped;
        Reason = reason.Length > ReasonLength ? reason[..ReasonLength] : reason;
        FinishedAt = now;
        Version++;
    }

    /// <summary>A batch of contents went through: <paramref name="scanned"/> of them, <paramref name="changed"/> migrated.</summary>
    public void ContentsBatch(int scanned, int changed)
    {
        ContentsDone += scanned;
        ContentsScanned += scanned;
        ContentsChanged += changed;
        Version++;
    }

    public void ContentsFinished()
    {
        Phase = PostsPhase;
        Version++;
    }

    /// <summary>A batch of posts went through, up to <paramref name="lastPostId"/>.</summary>
    public void PostsBatch(int lastPostId, int scanned, int changed)
    {
        LastPostId = lastPostId;
        PostsScanned += scanned;
        PostsChanged += changed;
        Version++;
    }

    /// <summary>Adds warnings: the count always, the JSON list (<paramref name="keep"/>, already capped) when given.</summary>
    public void Warn(int count, string? keep)
    {
        WarningCount += count;
        if (keep is not null) WarningsJson = keep;
        Version++;
    }

    public void Complete(DateTimeOffset now)
    {
        State = Completed;
        FinishedAt = now;
        Version++;
    }
}
