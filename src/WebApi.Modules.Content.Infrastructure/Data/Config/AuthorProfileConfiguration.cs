using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Config;

public sealed class AuthorProfileConfiguration : IEntityTypeConfiguration<AuthorProfile>
{
    public void Configure(EntityTypeBuilder<AuthorProfile> author)
    {
        author.ToTable("author_profiles");
        author.Property(a => a.Slug).HasMaxLength(AuthorProfile.MaxSlug);
        author.Property(a => a.UserId).HasMaxLength(AuthorProfile.MaxUserId);
        author.Property(a => a.PhotoUrl).HasMaxLength(AuthorProfile.MaxUrl);
        author.Ignore(a => a.Texts);
        author.Ignore(a => a.Links);
        author.HasIndex(a => new { a.TenantId, a.Slug }).IsUnique();
    }
}
