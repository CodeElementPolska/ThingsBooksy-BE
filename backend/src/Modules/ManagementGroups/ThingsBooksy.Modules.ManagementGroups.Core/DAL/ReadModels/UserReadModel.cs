using ThingsBooksy.Shared.Abstractions.Events.Users;
using ThingsBooksy.Shared.Infrastructure.ReadModels;

namespace ThingsBooksy.Modules.ManagementGroups.Core.DAL.ReadModels;

/// <summary>
/// Local copy of a user owned by the Users module, stored in <c>management_groups.user_copies</c>
/// with <see cref="UserData"/> as one jsonb column. It is fed by <see cref="UserSignedUp"/>.
/// </summary>
internal sealed class UserReadModel : ReadModel<UserData>
{
    private UserReadModel() { }

    internal static UserReadModel Upsert(UserSignedUp @event)
        => new()
        {
            Id = @event.UserId,
            Version = @event.Version,
            Data = new UserData(@event.Data.Email.ToLowerInvariant())
        };
}
