using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Config;

/// <summary>The tenant's workflow switch: one row per tenant.</summary>
public sealed class WorkflowSettingsConfiguration : IEntityTypeConfiguration<WorkflowSettings>
{
    public void Configure(EntityTypeBuilder<WorkflowSettings> s)
    {
        s.ToTable("workflow_settings");
        s.Property(x => x.UpdatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        s.Property(x => x.Version).IsConcurrencyToken();
        s.HasIndex(x => x.TenantId).IsUnique();
    }
}

/// <summary>The workflow commands carried out: one row per post and command id, written with the change.</summary>
public sealed class WorkflowCommandConfiguration : IEntityTypeConfiguration<WorkflowCommandRecord>
{
    public void Configure(EntityTypeBuilder<WorkflowCommandRecord> c)
    {
        c.ToTable("workflow_commands");
        c.Property(x => x.CommandKey).HasMaxLength(WorkflowCommandRecord.HashLength);
        c.Property(x => x.RequestHash).HasMaxLength(WorkflowCommandRecord.HashLength);
        c.Property(x => x.RunId).HasMaxLength(WorkflowCommandRecord.MaxIdLength);
        c.Property(x => x.Type).HasMaxLength(WorkflowCommandRecord.TypeLength);
        c.Property(x => x.SentBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        c.Property(x => x.DecidedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        c.Property(x => x.TaskId).HasMaxLength(WorkflowCommandRecord.MaxIdLength);
        c.HasIndex(x => new { x.PostId, x.CommandKey }).IsUnique();
    }
}

/// <summary>A section's own processing time on a press.</summary>
public sealed class SectionProcessingTimeConfiguration : IEntityTypeConfiguration<SectionProcessingTime>
{
    public void Configure(EntityTypeBuilder<SectionProcessingTime> t)
    {
        t.ToTable("section_processing_times");
        t.Property(x => x.PressId).HasMaxLength(DataSchemaConstants.SlugLength);
        t.Property(x => x.UpdatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        t.HasIndex(x => new { x.PressId, x.UnitId }).IsUnique();
    }
}

/// <summary>Withdrawn files replaced in live posts (MD3): their work items.</summary>
public sealed class AssetWithdrawalConfiguration : IEntityTypeConfiguration<AssetWithdrawal>
{
    public void Configure(EntityTypeBuilder<AssetWithdrawal> w)
    {
        w.ToTable("asset_withdrawals");
        w.Property(x => x.Id).ValueGeneratedNever();
        w.Property(x => x.Reason).HasMaxLength(AssetWithdrawal.ReasonLength);
        w.Property(x => x.State).HasMaxLength(AssetWithdrawal.StateLength);
        w.Property(x => x.Title).HasMaxLength(AssetWithdrawal.TitleLength);
        w.Property(x => x.WithdrawnBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        w.Property(x => x.OwnerId).HasMaxLength(DataSchemaConstants.UserIdLength);
        w.Property(x => x.ClosedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        w.Property(x => x.UnitPath).HasMaxLength(Core.Common.UnitPathRules.MaxLength);
        w.Property(x => x.Version).IsConcurrencyToken();
        w.Ignore(x => x.IsClosed);
        w.Ignore(x => x.Originals);
        w.HasIndex(x => x.PostId);
        w.HasIndex(x => x.ItemId);
    }
}
