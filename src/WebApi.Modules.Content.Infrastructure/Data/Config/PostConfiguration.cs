using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Config;

/// <summary>The Post aggregate. Oracle's column types for the documents are set in <see cref="ContentDbContext"/>.</summary>
public sealed class PostConfiguration : IEntityTypeConfiguration<Post>
{
    public void Configure(EntityTypeBuilder<Post> post)
    {
        // Retain deployed table/column names until an explicit data migration is planned.
        post.ToTable("articles");
        post.Property(a => a.PressId).HasMaxLength(DataSchemaConstants.SlugLength);
        // The primary category keeps its column; all the categories (the primary one too) are rows of post_categories.
        post.Property(a => a.PrimaryCategoryId).HasColumnName("CategoryId").HasMaxLength(DataSchemaConstants.SlugLength);
        post.Property(a => a.UnitPath).HasMaxLength(UnitPathRules.MaxLength);
        post.Property(a => a.Title).HasMaxLength(300);
        post.Property(a => a.PreviewTokenHash).HasMaxLength(64);
        post.HasIndex(a => a.PreviewTokenHash);
        post.Property(a => a.OwnerId).HasMaxLength(DataSchemaConstants.UserIdLength);
        post.Property(a => a.State).HasConversion<string>().HasMaxLength(32);
        // The kind, a DynamicFields root field key (the enum names were migrated to keys by PostKindsAsFieldKeys).
        post.Property(a => a.PostKind).HasColumnName("Type").HasMaxLength(PostKinds.MaxLength).HasDefaultValue(PostKinds.Article);
        post.Property(a => a.PublishedUrlPrefix).HasMaxLength(UrlPrefixes.MaxLength);
        post.Property(a => a.ScheduledUrlPrefix).HasMaxLength(UrlPrefixes.MaxLength);
        post.Property(a => a.PublishedUrlPattern).HasMaxLength(UrlPatterns.MaxLength);
        post.Property(a => a.ScheduledUrlPattern).HasMaxLength(UrlPatterns.MaxLength);
        post.Property(a => a.PublicId).HasMaxLength(32);
        post.Property(a => a.Language).HasMaxLength(PostTranslationRules.MaxLanguageLength);
        post.Ignore(a => a.WasPublished);
        post.Property(a => a.SchemaId).HasMaxLength(128).HasDefaultValue("legacy.basic");
        post.Property(a => a.SchemaVersion).HasDefaultValue(1);
        post.Property(a => a.DocumentJson).HasDefaultValue("{}");
        post.Property(a => a.PublishedDocumentJson);
        post.Property(a => a.TranslationsJson).HasDefaultValue("[]");
        post.Property(a => a.PublishedTranslationsJson);
        post.Ignore(a => a.Translations);
        post.Ignore(a => a.PublishedTranslations);
        post.Property(a => a.PublishedTitle).HasMaxLength(300);
        post.Property(a => a.RunId).HasMaxLength(soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate.WorkflowCommandRecord.MaxIdLength);
        post.HasIndex(a => a.RunId).IsUnique(); // a run is one post's
        post.Property(a => a.Version).IsConcurrencyToken();
        foreach (var user in new[] { nameof(Post.AcceptedBy), nameof(Post.AssigneeId), nameof(Post.ReviewerId), nameof(Post.ScheduledBy), nameof(Post.PublishedBy) })
            post.Property(user).HasMaxLength(DataSchemaConstants.UserIdLength);
        post.Property(a => a.CorrectionNote).HasMaxLength(Post.MaxNote);
        post.Property(a => a.CorrectionAnswer).HasMaxLength(Post.MaxNote);
        post.Property(a => a.TransferredFromShift).HasMaxLength(DataSchemaConstants.SlugLength);
        post.Ignore(a => a.Scopes);
        post.Ignore(a => a.IsWorkflowManaged);
        post.Ignore(a => a.IsRunOver);
        post.Ignore(a => a.IsScheduleHeld);
        post.Ignore(a => a.Categories);
        post.Ignore(a => a.TermIds);
        post.Ignore(a => a.PrimaryTermId);
        post.Ignore(a => a.CategoryKeys);
        post.HasIndex(a => new { a.State, a.PrimaryCategoryId });
        post.HasIndex(a => a.UnitId);
        post.HasIndex(a => a.OwnerId);
        post.HasIndex(a => a.AssigneeId);
        post.HasIndex(a => a.PublicId).IsUnique();
        post.HasMany(a => a.History).WithOne().HasForeignKey("ArticleId").OnDelete(DeleteBehavior.Cascade);
        post.Navigation(a => a.History).UsePropertyAccessMode(PropertyAccessMode.Field);
        post.HasMany(a => a.ContentLinks).WithOne().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Cascade);
        post.Navigation(a => a.ContentLinks).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_contents");
        post.HasMany(a => a.Slugs).WithOne().HasForeignKey(s => s.PostId).OnDelete(DeleteBehavior.Cascade);
        // Always loaded, like the addresses: a publication takes its addresses from them.
        post.Navigation(a => a.Slugs).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        post.HasMany(a => a.Addresses).WithOne().HasForeignKey(a => a.PostId).OnDelete(DeleteBehavior.Cascade);
        post.Navigation(a => a.Addresses).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_addresses").AutoInclude();
        post.Property(a => a.PublishedPinsJson);
        // What DynamicFields last checked of the tree (partial validate's hashes): written on its own, never compared.
        post.Property(a => a.CheckedTreeJson);
        post.Ignore(a => a.PublishedPins);
        post.Ignore(a => a.CanBeUnpublished);
        post.HasIndex(a => a.PublishedUrlPrefix);
        // Always loaded: the post's scopes (every rights check) need its categories.
        post.HasMany(a => a.CategoryLinks).WithOne().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Cascade);
        post.Navigation(a => a.CategoryLinks).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_categories").AutoInclude();
        post.Ignore(a => a.Contents);
        post.Ignore(a => a.Root);
        // Revisions are read only by the revision routes: never included with the post, but a change adds its new ones.
        post.Property(a => a.RevisionKey).HasMaxLength(64);
        post.HasMany(a => a.Revisions).WithOne().HasForeignKey(r => r.PostId).OnDelete(DeleteBehavior.Cascade);
        post.Navigation(a => a.Revisions).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_revisions");
        // Rows that predate the split get false from the migration (the backfill then splits them); new rows are written true.
    }
}

/// <summary>A post's revisions (append-only): one row per working revision or publication, unique by number per post.</summary>
public sealed class PostRevisionConfiguration : IEntityTypeConfiguration<PostRevision>
{
    public void Configure(EntityTypeBuilder<PostRevision> r)
    {
        r.ToTable("post_revisions");
        r.Property(x => x.Kind).HasMaxLength(16);
        r.Property(x => x.By).HasMaxLength(DataSchemaConstants.UserIdLength);
        r.Property(x => x.Action).HasMaxLength(PostRevision.ActionLength);
        r.Property(x => x.State).HasConversion<string>().HasMaxLength(32);
        r.Property(x => x.Title).HasMaxLength(300);
        r.Property(x => x.SchemaId).HasMaxLength(128);
        r.Ignore(x => x.Document);
        r.Ignore(x => x.Contents);
        r.Ignore(x => x.Pins);
        r.HasIndex(x => new { x.PostId, x.Revision }).IsUnique();
    }
}

/// <summary>
/// A post's public addresses, the live and the earlier ones. Not unique across posts: an address a post gave up may be
/// taken by another, and both keep their row (<see cref="PostAddress.Holder"/> says whose it is).
/// </summary>
public sealed class PostAddressConfiguration : IEntityTypeConfiguration<PostAddress>
{
    public void Configure(EntityTypeBuilder<PostAddress> address)
    {
        address.ToTable("post_addresses");
        address.Property(a => a.Culture).HasMaxLength(35);
        address.Property(a => a.Prefix).HasMaxLength(UrlPrefixes.MaxLength);
        address.Property(a => a.Slug).HasMaxLength(PostSlug.MaxLength);
        address.Ignore(a => a.Path);
        address.HasIndex(a => new { a.PostId, a.Culture, a.Prefix, a.Slug }).IsUnique();
        address.HasIndex(a => new { a.Slug, a.Prefix });
    }
}

/// <summary>A post kind's own URL pattern: one row per kind in the tenant (none: the kind's default pattern).</summary>
public sealed class PostKindUrlConfiguration : IEntityTypeConfiguration<PostKindUrl>
{
    public void Configure(EntityTypeBuilder<PostKindUrl> row)
    {
        row.ToTable("post_kind_urls");
        row.Property(r => r.Kind).HasMaxLength(PostKinds.MaxLength);
        row.Property(r => r.Pattern).HasMaxLength(UrlPatterns.MaxLength);
        row.Property(r => r.UpdatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        row.Property(r => r.Version).IsConcurrencyToken();
        row.HasIndex(r => new { r.TenantId, r.Kind }).IsUnique();
    }
}

/// <summary>A post kind's settings as a content type: one row per kind in the tenant.</summary>
public sealed class PostKindSettingsConfiguration : IEntityTypeConfiguration<PostKindSettings>
{
    public void Configure(EntityTypeBuilder<PostKindSettings> row)
    {
        row.ToTable("post_kind_settings");
        row.Property(r => r.Kind).HasMaxLength(PostKinds.MaxLength);
        row.Property(r => r.UrlPrefix).HasMaxLength(UrlPrefixes.MaxLength);
        row.Property(r => r.UpdatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        row.Property(r => r.Version).IsConcurrencyToken();
        row.Ignore(r => r.Names);
        row.Ignore(r => r.PressIds);
        row.HasIndex(r => new { r.TenantId, r.Kind }).IsUnique();
    }
}

/// <summary>The idempotency keys posts were created with: one per key hash in the tenant.</summary>
public sealed class PostCreateKeyConfiguration : IEntityTypeConfiguration<PostCreateKey>
{
    public void Configure(EntityTypeBuilder<PostCreateKey> key)
    {
        key.ToTable("post_create_keys");
        key.Property(k => k.KeyHash).HasMaxLength(PostCreateKey.HashLength);
        key.Property(k => k.OwnerId).HasMaxLength(DataSchemaConstants.UserIdLength);
        key.HasIndex(k => k.KeyHash).IsUnique();
        key.HasOne<Post>().WithMany().HasForeignKey(k => k.PostId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>A post's categories (the primary one included): one row per category, unique per post.</summary>
public sealed class PostCategoryConfiguration : IEntityTypeConfiguration<PostCategory>
{
    public void Configure(EntityTypeBuilder<PostCategory> category)
    {
        category.ToTable("post_categories");
        category.Property(c => c.CategoryId).HasMaxLength(DataSchemaConstants.SlugLength);
        category.HasIndex(c => new { c.PostId, c.CategoryId }).IsUnique();
        category.HasIndex(c => c.CategoryId);
        category.HasIndex(c => c.TermId);
    }
}

/// <summary>
/// The public lists' index: one row per live post, its languages (sorted by the day it first went live) and the concepts it
/// names. Deleted with the post.
/// </summary>
public sealed class PostListingConfiguration : IEntityTypeConfiguration<PostListing>
{
    public void Configure(EntityTypeBuilder<PostListing> listing)
    {
        listing.ToTable("post_listings");
        listing.HasIndex(l => l.PostId).IsUnique();
        listing.HasIndex(l => l.ConceptsIndexed);
        listing.HasIndex(l => l.AuthorsIndexed);
        // The content.posts lookup: newest first, and by the language a post was written in.
        listing.Property(l => l.Language).HasMaxLength(PostListingLanguage.MaxLength);
        listing.HasIndex(l => l.SortAt);
        listing.HasIndex(l => new { l.Language, l.SortAt });
        listing.HasOne<Post>().WithMany().HasForeignKey(l => l.PostId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PostListingAuthorConfiguration : IEntityTypeConfiguration<PostListingAuthor>
{
    public void Configure(EntityTypeBuilder<PostListingAuthor> author)
    {
        author.ToTable("post_listing_authors");
        author.Property(a => a.AuthorKey).HasMaxLength(PostListingAuthor.MaxLength);
        author.HasIndex(a => new { a.PostId, a.AuthorKey }).IsUnique();
        author.HasIndex(a => a.AuthorKey);
        author.HasOne<Post>().WithMany().HasForeignKey(a => a.PostId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PostListingLanguageConfiguration : IEntityTypeConfiguration<PostListingLanguage>
{
    public void Configure(EntityTypeBuilder<PostListingLanguage> language)
    {
        language.ToTable("post_listing_languages");
        language.Property(l => l.Language).HasMaxLength(PostListingLanguage.MaxLength);
        language.HasIndex(l => new { l.PostId, l.Language }).IsUnique();
        language.HasIndex(l => new { l.Language, l.SortAt });
        language.HasOne<Post>().WithMany().HasForeignKey(l => l.PostId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PostListingConceptConfiguration : IEntityTypeConfiguration<PostListingConcept>
{
    public void Configure(EntityTypeBuilder<PostListingConcept> concept)
    {
        concept.ToTable("post_listing_concepts");
        concept.Property(c => c.ConceptId).HasMaxLength(PostListingConcept.MaxLength);
        concept.HasIndex(c => new { c.PostId, c.ConceptId }).IsUnique();
        concept.HasIndex(c => c.ConceptId);
        concept.HasOne<Post>().WithMany().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Cascade);
    }
}
