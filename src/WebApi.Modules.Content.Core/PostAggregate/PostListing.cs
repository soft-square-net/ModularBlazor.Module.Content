namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// A live post in the public lists (newest first, by language, section term and concept): one row per post while it is
/// live, kept by the same save that changes what readers get. <see cref="SortAt"/> is the day it first went live (the
/// date news addresses carry), so a correction does not move it up. <see cref="ConceptsIndexed"/> says whether its
/// <see cref="PostListingConcept"/> rows are those of its live version: they come from the Keyword values of its document,
/// which only DynamicFields can point out, so they are filled after the save (and again after each new version).
/// </summary>
public sealed class PostListing : EntityBase<int>, ITenantOwned
{
    private PostListing() { } // EF Core

    public PostListing(int postId, DateTimeOffset sortAt)
    {
        PostId = postId;
        SortAt = sortAt;
    }

    public string TenantId { get; set; } = "";
    public int PostId { get; private set; }
    public DateTimeOffset SortAt { get; private set; }
    public bool ConceptsIndexed { get; private set; }

    /// <summary>A new live version: its date (unchanged for a post already dated) and, when its values may have changed, its concepts to read again.</summary>
    public void Relist(DateTimeOffset sortAt, bool newValues)
    {
        SortAt = sortAt;
        if (newValues) ConceptsIndexed = false;
    }

    public void MarkConceptsIndexed() => ConceptsIndexed = true;
}

/// <summary>A language a live post is listed in (<see cref="Language"/>: its subfolder segment, lower case), with its date to sort by.</summary>
public sealed class PostListingLanguage : EntityBase<int>, ITenantOwned
{
    public const int MaxLength = 35;

    private PostListingLanguage() { } // EF Core

    public PostListingLanguage(int postId, string language, DateTimeOffset sortAt)
    {
        PostId = postId;
        Language = language;
        SortAt = sortAt;
    }

    public string TenantId { get; set; } = "";
    public int PostId { get; private set; }
    public string Language { get; private set; } = "";
    public DateTimeOffset SortAt { get; private set; }

    public void Resort(DateTimeOffset sortAt) => SortAt = sortAt;
}

/// <summary>A Keywords concept a live post names (any Keyword value of its document, root or child), by its id as the values hold it.</summary>
public sealed class PostListingConcept : EntityBase<int>, ITenantOwned
{
    public const int MaxLength = 64;

    private PostListingConcept() { } // EF Core

    public PostListingConcept(int postId, string conceptId)
    {
        PostId = postId;
        ConceptId = conceptId;
    }

    public string TenantId { get; set; } = "";
    public int PostId { get; private set; }
    public string ConceptId { get; private set; } = "";
}
