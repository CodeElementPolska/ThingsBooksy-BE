using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using GroupCopy = ThingsBooksy.Modules.Resources.Core.DAL.ReadModels.GroupReadModel;

namespace ThingsBooksy.Modules.Resources.Core.DAL.Configurations;

internal class GroupCopyConfiguration : IEntityTypeConfiguration<GroupCopy>
{
    public void Configure(EntityTypeBuilder<GroupCopy> builder)
    {
        builder.ToTable("group_copies");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Version).IsRequired();
        // Data (OwnerId, MemberIds, Deleted) is one jsonb column (research.md R3).
        builder.ComplexProperty(x => x.Data, data => data.ToJson());
    }
}
