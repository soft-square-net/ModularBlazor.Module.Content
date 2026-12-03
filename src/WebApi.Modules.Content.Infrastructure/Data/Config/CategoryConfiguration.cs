using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Config;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> category)
    {
        category.ToTable("categories");
        // A term can be a category of several presses: the key is (press, id), and the id alone finds them all.
        category.HasKey(c => new { c.PressId, c.Id });
        category.Property(c => c.Id).HasMaxLength(DataSchemaConstants.SlugLength);
        category.Property(c => c.PressId).HasMaxLength(DataSchemaConstants.SlugLength);
        category.Property(c => c.NameEn).HasMaxLength(DataSchemaConstants.NameLength);
        category.Property(c => c.NameAr).HasMaxLength(DataSchemaConstants.NameLength);
        category.HasIndex(c => c.Id);
    }
}
