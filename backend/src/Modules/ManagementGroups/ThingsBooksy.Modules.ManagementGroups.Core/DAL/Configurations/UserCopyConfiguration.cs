using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UserCopy = ThingsBooksy.Modules.ManagementGroups.Core.DAL.ReadModels.UserReadModel;

namespace ThingsBooksy.Modules.ManagementGroups.Core.DAL.Configurations;

internal class UserCopyConfiguration : IEntityTypeConfiguration<UserCopy>
{
    public void Configure(EntityTypeBuilder<UserCopy> builder)
    {
        builder.ToTable("user_copies");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Version).IsRequired();
        // Data is one jsonb column. The unique index on lower("Data"->>'Email') cannot be modelled
        // by EF and is added as raw SQL in the migration (research.md R3).
        builder.ComplexProperty(x => x.Data, data => data.ToJson());
    }
}
