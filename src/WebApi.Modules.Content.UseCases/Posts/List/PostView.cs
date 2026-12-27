using System.Text.Json.Serialization;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.List;

/// <summary>Which list: the caller's own, the queue (accept/assign), their reviews, or the Desk's (approved and scheduled), or the published posts whose owners wait for a correction (the Desk's too), or the posts that wait too long for someone (Stuck, the Desk's too).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PostView>))]
public enum PostView { Mine, Queue, Review, Desk, Corrections, Stuck }
