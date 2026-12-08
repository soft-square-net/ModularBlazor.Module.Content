using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;

/// <summary>The states of an <see cref="AssetWithdrawal"/> as a work item.</summary>
public static class AssetWithdrawalStates
{
    /// <summary>The live post shows a placeholder: someone has to act.</summary>
    public const string Open = "open";
    /// <summary>The file was reinstated: it may be put back. Still needs a person.</summary>
    public const string Reinstated = "reinstated";
    /// <summary>The post was published again without the file.</summary>
    public const string Replaced = "replaced";
    /// <summary>The file is back in the live post.</summary>
    public const string PutBack = "put-back";
    /// <summary>Someone closed it without a change.</summary>
    public const string Dismissed = "dismissed";
    /// <summary>The post was taken down.</summary>
    public const string Unpublished = "unpublished";

    public static IReadOnlyList<string> Closed { get; } = [Replaced, PutBack, Dismissed, Unpublished];
}

/// <summary>Raised when a withdrawal is opened or changes state: the platform's work-item events in the same save.</summary>
/// <param name="Assigned">It is new: the owner is told.</param>
public sealed record AssetWithdrawalChanged(AssetWithdrawal Withdrawal, string PreviousState, bool Assigned) : IDomainEvent;

/// <summary>
/// MD3: a withdrawn file that was replaced by a placeholder in one post's live version: the owner's work item
/// (<c>content:asset-withdrawn:{id}</c>) and what "Put back" restores.
/// </summary>
public sealed class AssetWithdrawal : AggregateRoot<Guid>, ITenantOwned
{
    public const int ReasonLength = 16, StateLength = 16, TitleLength = 300;

    private AssetWithdrawal() { } // EF Core

    public string TenantId { get; set; } = "";
    public int PostId { get; private set; }
    public Guid ItemId { get; private set; }
    /// <summary>The withdrawn version; null: the whole file.</summary>
    public int? FileVersion { get; private set; }
    /// <summary><c>legal</c>, <c>rights</c> or <c>editorial</c>.</summary>
    public string Reason { get; private set; } = "";
    public string WithdrawnBy { get; private set; } = "";
    public DateTimeOffset WithdrawnAt { get; private set; }
    public string State { get; private set; } = AssetWithdrawalStates.Open;
    public string OwnerId { get; private set; } = "";
    public string Title { get; private set; } = "";
    public Guid? UnitId { get; private set; }
    public string? UnitPath { get; private set; }
    public string OriginalsJson { get; private set; } = "{}";
    public DateTimeOffset? ReinstatedAt { get; private set; }
    public string? ClosedBy { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public int Version { get; private set; }

    public bool IsClosed => AssetWithdrawalStates.Closed.Contains(State);

    public WithdrawnOriginals Originals => WithdrawnOriginals.Read(OriginalsJson);

    public static AssetWithdrawal Open(Post post, Guid itemId, int? fileVersion, string reason, string by, DateTimeOffset at,
        WithdrawnOriginals originals)
    {
        var title = post.PublishedTitle ?? post.Title;
        var withdrawal = new AssetWithdrawal
        {
            Id = Guid.CreateVersion7(at),
            PostId = post.Id,
            ItemId = itemId,
            FileVersion = fileVersion,
            Reason = reason,
            WithdrawnBy = by,
            WithdrawnAt = at,
            OwnerId = post.OwnerId,
            Title = title.Length > TitleLength ? title[..TitleLength] : title,
            UnitId = post.UnitId,
            UnitPath = post.UnitPath,
            OriginalsJson = originals.ToJson(),
            Version = 1
        };
        withdrawal.Raise(new AssetWithdrawalChanged(withdrawal, AssetWithdrawalStates.Open, true));
        return withdrawal;
    }

    /// <summary>The file was withdrawn again (or more of it): open again, keeping what was taken out before.</summary>
    public void WithdrawAgain(int? fileVersion, string reason, string by, DateTimeOffset at, WithdrawnOriginals more)
    {
        var previous = State;
        // Two versions withdrawn: the item covers the file.
        if (FileVersion != fileVersion) FileVersion = null;
        Reason = reason;
        WithdrawnBy = by;
        WithdrawnAt = at;
        ReinstatedAt = null;
        OriginalsJson = Originals.Add(more).ToJson();
        State = AssetWithdrawalStates.Open;
        Version++;
        if (previous != State) Raise(new AssetWithdrawalChanged(this, previous, false));
    }

    /// <summary>The file may be handed out again: nothing is put back by itself.</summary>
    public void Reinstate(DateTimeOffset at)
    {
        if (State != AssetWithdrawalStates.Open) return;
        ReinstatedAt = at;
        Move(AssetWithdrawalStates.Reinstated);
    }

    public void Close(string state, string by, DateTimeOffset at)
    {
        if (!AssetWithdrawalStates.Closed.Contains(state)) throw new DomainException(Texts.T("'{0}' does not close a withdrawal.", state));
        if (IsClosed) throw new DomainException(Texts.T("This withdrawal is already closed."));
        ClosedBy = by;
        ClosedAt = at;
        Move(state);
    }

    private void Move(string state)
    {
        var previous = State;
        State = state;
        Version++;
        Raise(new AssetWithdrawalChanged(this, previous, false));
    }
}
