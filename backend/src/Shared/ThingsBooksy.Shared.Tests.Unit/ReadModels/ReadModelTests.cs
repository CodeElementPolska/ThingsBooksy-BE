using ThingsBooksy.Shared.Abstractions.Events.Users;
using ThingsBooksy.Shared.Infrastructure.ReadModels;

namespace ThingsBooksy.Shared.Tests.Unit.ReadModels;

/// <summary>Story 017, FR-009 / DEC-3: a copy takes an event only when the event's version is higher.</summary>
public class ReadModelTests
{
    [Fact]
    [Trait("AC", "AC-14")]
    public void Apply_HigherVersion_TakesVersionAndData()
    {
        var copy = TestCopy.From(Event(version: 1, email: "first@test.com"));

        var taken = copy.Apply(Event(version: 2, email: "second@test.com"));

        Assert.True(taken);
        Assert.Equal(2, copy.Version);
        Assert.Equal(new UserData("second@test.com"), copy.Data);
    }

    [Fact]
    [Trait("AC", "AC-4")]
    public void Apply_EqualVersion_ChangesNothing()
    {
        var copy = TestCopy.From(Event(version: 3, email: "first@test.com"));

        var taken = copy.Apply(Event(version: 3, email: "second@test.com"));

        Assert.False(taken);
        Assert.Equal(3, copy.Version);
        Assert.Equal(new UserData("first@test.com"), copy.Data);
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public void Apply_LowerVersion_ChangesNothing()
    {
        var copy = TestCopy.From(Event(version: 5, email: "first@test.com"));

        var taken = copy.Apply(Event(version: 4, email: "second@test.com"));

        Assert.False(taken);
        Assert.Equal(5, copy.Version);
        Assert.Equal(new UserData("first@test.com"), copy.Data);
    }

    private static UserSignedUp Event(long version, string email)
        => new(Guid.CreateVersion7(), email) { Version = version, Data = new UserData(email) };

    private sealed class TestCopy : ReadModel<UserData>
    {
        private TestCopy() { }

        public static TestCopy From(UserSignedUp @event)
            => new() { Id = @event.UserId, Version = @event.Version, Data = @event.Data };
    }
}
