using soft.square.net.WebApi.Contracts.Providers;
using soft.square.net.WebApi.Contracts.Publishing;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases;

/// <summary>
/// The host's publish checks in memory: it answers <see cref="Answers"/> (none: no module provides a check) and keeps
/// every request. <see cref="Blocking"/>, <see cref="Warning"/> and <see cref="Silent"/> make a provider's answer.
/// </summary>
public sealed class FakePublishChecks : IPublishChecks
{
    public List<ProviderAnswer<PublishCheckResult>> Answers { get; } = [];
    public List<PublishCheckRequest> Requests { get; } = [];

    public Task<PublishCheckOutcome> CheckAsync(PublishCheckRequest request, CancellationToken ct = default)
    {
        if (!request.IsValid()) throw new ArgumentException("The request is not valid.", nameof(request));
        Requests.Add(request);
        return Task.FromResult(new PublishCheckOutcome([.. Answers]));
    }

    /// <summary>A provider whose finding blocks publishing.</summary>
    public static ProviderAnswer<PublishCheckResult> Blocking(string rule = "image-alt", string module = "seo", string key = "seo") =>
        new(module, key)
        {
            Result = new([new PublishFinding(rule, PublishCheckLevel.Blocks, "This image has no alternative text.")
            {
                Fix = "Add alternative text in the image block.",
                Where = new PublishFindingWhere(Content: "n1", Property: "image")
            }])
        };

    /// <summary>A provider with a warning only.</summary>
    public static ProviderAnswer<PublishCheckResult> Warning(string module = "seo", string key = "seo") =>
        new(module, key) { Result = new([new PublishFinding("headline-length", PublishCheckLevel.Warning, "The headline is long.")]) };

    /// <summary>A provider that did not answer.</summary>
    public static ProviderAnswer<PublishCheckResult> Silent(string module = "legal", string key = "legal") =>
        new(module, key) { Problem = "The legal module could not be reached." };
}
