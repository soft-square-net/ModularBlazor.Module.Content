namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Schedule;

/// <summary>
/// Desk schedules the current version for publication; any later edit cancels the schedule. The publish checks are asked
/// now, for the version that will go live; with <paramref name="OverrideReason"/>, it is scheduled anyway when they stop it
/// (<see cref="ContentPermissions.PublishOverride"/>).
/// </summary>
public sealed record SchedulePostCommand(int Id, int Version, DateTimeOffset PublishAt, string? OverrideReason = null)
    : ICommand<Result<PostDetail>>;
