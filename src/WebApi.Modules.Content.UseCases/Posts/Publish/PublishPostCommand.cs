namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Publish;

/// <summary>
/// Desk publishes the current version now. With <paramref name="OverrideReason"/>, publish anyway when the publish checks
/// stop it (<see cref="ContentPermissions.PublishOverride"/>; the reason is kept in the history).
/// </summary>
public sealed record PublishPostCommand(int Id, int Version, string? OverrideReason = null) : ICommand<Result<PostDetail>>;
