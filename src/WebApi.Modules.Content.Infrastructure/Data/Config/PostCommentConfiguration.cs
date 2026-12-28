using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Content.Core.CommentAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Config;

public sealed class PostCommentConfiguration : IEntityTypeConfiguration<PostComment>
{
    public void Configure(EntityTypeBuilder<PostComment> c)
    {
        c.ToTable("post_comments");
        c.Property(x => x.Id).ValueGeneratedNever();
        c.Property(x => x.NodeId).HasMaxLength(PostComment.MaxNode);
        c.Property(x => x.Author).HasMaxLength(DataSchemaConstants.UserIdLength);
        c.Property(x => x.ResolvedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        c.Property(x => x.Text).HasMaxLength(PostComment.MaxText);
        c.Ignore(x => x.IsThreadStart);
        c.Ignore(x => x.IsResolved);
        c.HasIndex(x => x.PostId);
    }
}
