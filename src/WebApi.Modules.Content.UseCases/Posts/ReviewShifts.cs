using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts;

/// <summary>
/// Which shift gives a reviewer the review of a post now. This module knows nothing of shifts; the platform's grants name
/// where they come from (<c>shift:{id}</c>, <see cref="GrantSources.Shift"/>), so a post can show the shift that holds its
/// review without whoever assigns it having to name it.
/// </summary>
public sealed class ReviewShifts(IGrantStore grants, TimeProvider clock, IServiceProvider? services = null)
{
    private static readonly string ShiftSource = GrantSources.Shift("");

    /// <summary>The refusal of a reviewer who does not hold the review now, naming them; never their user id.</summary>
    public async Task<Result> NotAReviewerAsync(string userId, CancellationToken ct) =>
        Result.Conflict(await NameOfAsync(userId, ct) is { Length: > 0 } name
            ? Texts.T("'{0}' does not hold the review right for this post now (is their shift running?).", name)
            : Texts.T("The person you chose does not hold the review right for this post now (is their shift running?)."));

    private async Task<string?> NameOfAsync(string userId, CancellationToken ct)
    {
        if (services?.GetService(typeof(IUserNames)) is not IUserNames names) return null;
        try
        {
            return (await names.ResolveAsync([userId], ct)).FirstOrDefault(n => n.UserId == userId)?.DisplayName;
        }
        catch (Exception e) when (e is UserNamesUnavailableException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The shift of the user's active <c>content.review</c> grant on these scopes: <paramref name="preferred"/> when it is
    /// one of them, else the one that started last. Null when no shift gives the review (a standing grant, a platform role).
    /// </summary>
    public async Task<string?> OfReviewAsync(string userId, IReadOnlyCollection<string> scopes, string? preferred, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var shifts = (await grants.ListAsync(userId, null, ct) ?? [])
            .Where(g => g.Permission == ContentPermissions.Review && g.Source.StartsWith(ShiftSource, StringComparison.Ordinal)
                && g.Source.Length > ShiftSource.Length && g.IsActiveAt(now) && g.Covers(scopes))
            .OrderByDescending(g => g.ValidFrom ?? g.CreatedAt)
            .Select(g => g.Source[ShiftSource.Length..])
            .ToList();
        return preferred is not null && shifts.Contains(preferred) ? preferred : shifts.FirstOrDefault();
    }
}
