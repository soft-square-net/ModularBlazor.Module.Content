namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>The body of <see cref="Schedule"/>. Its name is the OpenAPI schema name: keep it stable.</summary>
/// <param name="OverrideReason">Schedule it anyway when the publish checks stop it, for this reason
/// (<c>content.publish-override</c>; kept in the post's history). Leave it out to be stopped.</param>
public sealed record ScheduleRequest(int Version, DateTimeOffset PublishAt, string? OverrideReason = null);
