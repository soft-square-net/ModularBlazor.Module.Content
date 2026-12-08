using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Content.Core.MigrationAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Config;

/// <summary>The runs of field-version migrations (proposal #22): their place and counts, so a stopped run goes on.</summary>
public sealed class FieldMigrationRunConfiguration : IEntityTypeConfiguration<FieldMigrationRun>
{
    public void Configure(EntityTypeBuilder<FieldMigrationRun> r)
    {
        r.ToTable("field_migration_runs");
        r.Property(x => x.TenantId).HasMaxLength(64);
        r.Property(x => x.FieldKey).HasMaxLength(FieldMigrationRun.FieldLength);
        r.Property(x => x.State).HasMaxLength(16);
        r.Property(x => x.Phase).HasMaxLength(16);
        r.Property(x => x.StartedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        r.Property(x => x.Reason).HasMaxLength(FieldMigrationRun.ReasonLength);
        r.Property(x => x.Version).IsConcurrencyToken();
        r.HasIndex(x => new { x.TenantId, x.FieldKey });
    }
}
