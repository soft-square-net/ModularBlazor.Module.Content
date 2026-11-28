namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>The body of <see cref="Unpublish"/>. Its name is the OpenAPI schema name: keep it stable.</summary>
public sealed record UnpublishRequest(int Version, string? Reason = null, string? Note = null);
