using System;
using ThingsBooksy.Shared.Abstractions.Messaging;

namespace ThingsBooksy.Shared.Abstractions.Events.Users;

public record UserSignedUp(Guid UserId, string Email) : IEvent, IReadModelEvent<UserData>
{
    public long Version { get; init; } = 1;
    public UserData Data { get; init; } = null!;

    Guid IReadModelEvent<UserData>.ReadModelId => UserId;
}
