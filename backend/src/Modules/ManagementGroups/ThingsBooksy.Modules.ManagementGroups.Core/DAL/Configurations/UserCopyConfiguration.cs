using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL.ReadModels;

namespace ThingsBooksy.Modules.ManagementGroups.Core.DAL.Configurations;

internal class UserCopyConfiguration : IEntityTypeConfiguration<UserReadModel>
{
    public void Configure(EntityTypeBuilder<UserReadModel> builder)
    {
        builder.ToTable("user_copies");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        // A writer that lost a race fails and is retried instead of overwriting a newer copy (FR-009).
        builder.Property(x => x.Version).IsRequired().IsConcurrencyToken();
        // Data is one jsonb column. The unique index on lower("Data"->>'Email') cannot be modelled
        // by EF and is added as raw SQL in the migration (research.md R3).
        builder.ComplexProperty(x => x.Data, data => data.ToJson());
    }
}
