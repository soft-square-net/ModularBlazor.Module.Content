using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Config;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> category)
    {
        category.ToTable("categories");
        category.Property(c => c.Id).HasMaxLength(DataSchemaConstants.SlugLength);
        category.Property(c => c.PressId).HasMaxLength(DataSchemaConstants.SlugLength);
        category.Property(c => c.NameEn).HasMaxLength(DataSchemaConstants.NameLength);
        category.Property(c => c.NameAr).HasMaxLength(DataSchemaConstants.NameLength);
        category.Ignore(c => c.Scopes);
        category.HasIndex(c => c.PressId);
        // A term is at most one category of a press: checked when a category is added, not by a unique index, because
        // Oracle counts (press, null) rows as duplicates.
        category.HasIndex(c => new { c.PressId, c.TermId });
    }
}
