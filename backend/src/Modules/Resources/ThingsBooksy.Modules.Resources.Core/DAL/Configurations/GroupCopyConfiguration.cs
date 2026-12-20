using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThingsBooksy.Modules.Resources.Core.DAL.ReadModels;

namespace ThingsBooksy.Modules.Resources.Core.DAL.Configurations;

internal class GroupCopyConfiguration : IEntityTypeConfiguration<GroupReadModel>
{
    public void Configure(EntityTypeBuilder<GroupReadModel> builder)
    {
        builder.ToTable("group_copies");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        // A writer that lost a race fails and is retried instead of overwriting a newer copy (FR-009).
        builder.Property(x => x.Version).IsRequired().IsConcurrencyToken();
        // Data (OwnerId, MemberIds, Deleted) is one jsonb column (research.md R3).
        builder.ComplexProperty(x => x.Data, data => data.ToJson());
    }
}
