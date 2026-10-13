using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.Infrastructure.Contexts;
using ThingsBooksy.Shared.IntegrationTests;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Integration tests for GroupDeletedHandler (T071).
///
/// Verifies that the handler is idempotent: handling a GroupDeleted event a second time for a group
/// that was already cleaned up must not throw and must not alter any row.
///
/// Story 017 (FR-007, FR-009, ASM-19): the event carries the group's version and resulting state
/// (Deleted = true); the Resources group copy (ReadModel&lt;GroupState&gt;) is kept and marked deleted
/// instead of disappearing (AC-14), and the cascade (hard-delete schemas, soft-delete instances) is
/// applied once however often the event is handled (AC-4).
///
/// The handler is invoked directly via DI (IEventHandler&lt;GroupDeleted&gt;), so the redelivery is
/// deterministic and does not depend on background delivery. Arrange seeds through EF.
/// </summary>
[Collection("IntegrationTestCollection")]
public class GroupDeletedHandlerTests : IntegrationTestBase
{
    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;
    private readonly ResourcesResourceSchemaFactory _schemas;
    private readonly ResourcesResourceInstanceFactory _instances;

    public GroupDeletedHandlerTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
        _schemas = new ResourcesResourceSchemaFactory(factory);
        _instances = new ResourcesResourceInstanceFactory(factory);
    }

    // -----------------------------------------------------------------------------------------
    // T071 — Redelivered GroupDeleted event is a no-op (idempotency contract)
    // -----------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-4")]
    [Trait("AC", "AC-14")]
    public async Task GroupDeletedHandler_RedeliveredEvent_IsNoOp()
    {
        // Arrange — group copy (version 1), 2 schemas and 5 instances seeded through EF
        var owner = await _users.CreateUserAsync("gdh_idempotent_owner@test.com");
        var group = await _groups.CreateGroupReadModelAsync(owner.UserId);
        var groupId = group.Id;

        var schema1 = await _schemas.CreateResourceSchemaAsync(groupId, owner.UserId, "HandlerType1");
        var schema2 = await _schemas.CreateResourceSchemaAsync(groupId, owner.UserId, "HandlerType2");
        await _instances.CreateResourceInstanceAsync(schema1, owner.UserId, "HandlerInst1");
        await _instances.CreateResourceInstanceAsync(schema1, owner.UserId, "HandlerInst2");
        await _instances.CreateResourceInstanceAsync(schema1, owner.UserId, "HandlerInst3");
        await _instances.CreateResourceInstanceAsync(schema2, owner.UserId, "HandlerInst4");
        await _instances.CreateResourceInstanceAsync(schema2, owner.UserId, "HandlerInst5");

        var groupDeletedEvent = new GroupDeleted(groupId)
        {
            Version = group.Version + 1,
            Data = new GroupState(owner.UserId, Array.Empty<Guid>(), true),
        };

        // Act — first handling: clean up schemas, soft-delete instances, mark the copy deleted
        await InvokeHandlerAsync(groupDeletedEvent);

        // Assert after the first handling
        DateTime?[] deletedAtAfterFirst;
        using (var scope = CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResourcesDbContext>();

            var copy = await db.GroupCopies.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId);
            Assert.NotNull(copy);
            Assert.True(copy.Data.Deleted, "The group copy must be kept and marked deleted.");
            Assert.Equal(group.Version + 1, copy.Version);

            var schemas = await db.ResourceSchemas
                .IgnoreQueryFilters()
                .Where(t => t.GroupId == groupId)
                .ToListAsync();
            Assert.Empty(schemas);

            var instances = await db.ResourceInstances
                .IgnoreQueryFilters()
                .Where(i => i.GroupId == groupId)
                .OrderBy(i => i.Id)
                .ToListAsync();
            Assert.Equal(5, instances.Count);
            Assert.All(instances, i => Assert.NotNull(i.DeletedAt));
            deletedAtAfterFirst = instances.Select(i => i.DeletedAt).ToArray();
        }

        // Act — second handling of the same event (redelivery)
        var exception = await Record.ExceptionAsync(() => InvokeHandlerAsync(groupDeletedEvent));
        Assert.Null(exception);

        // Assert — nothing changed (the handler was a true no-op)
        using (var scope = CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ResourcesDbContext>();

            var instances = await db.ResourceInstances
                .IgnoreQueryFilters()
                .Where(i => i.GroupId == groupId)
                .OrderBy(i => i.Id)
                .ToListAsync();
            Assert.Equal(deletedAtAfterFirst, instances.Select(i => i.DeletedAt).ToArray());

            var schemaCount = await db.ResourceSchemas
                .IgnoreQueryFilters()
                .CountAsync(t => t.GroupId == groupId);
            Assert.Equal(0, schemaCount);

            var copy = await db.GroupCopies.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId);
            Assert.NotNull(copy);
            Assert.True(copy.Data.Deleted);
            Assert.Equal(group.Version + 1, copy.Version);
        }
    }

    // -----------------------------------------------------------------------------------------
    // DI helper — resolves a fresh IEventHandler<GroupDeleted> scope and invokes the handler
    // -----------------------------------------------------------------------------------------

    private async Task InvokeHandlerAsync(GroupDeleted @event)
    {
        using var scope = Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextAccessor>().Context = Context.Empty;
        var handler = scope.ServiceProvider.GetRequiredService<IEventHandler<GroupDeleted>>();
        await handler.HandleAsync(@event);
    }
}
