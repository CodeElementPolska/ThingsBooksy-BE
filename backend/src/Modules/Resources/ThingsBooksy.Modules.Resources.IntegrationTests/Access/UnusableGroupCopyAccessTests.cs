using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.Core.Domain;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Access;

/// <summary>
/// Story 017, second test pass: the access checks and group lookups of Resources when the group copy
/// grants nothing, while a schema and an instance of the group are still stored.
///
/// - AC-14 / FR-010 (ASM-13): a copy with Deleted = true is treated exactly like a missing copy, so the
///   person it still names as owner, and the one it still names as member, cannot use the group.
/// - AC-9 (F-11) and the spec edge case "an existing development database after the upgrade": a group
///   with no copy at all gives today's unknown-group answers.
///
/// Arrange = EF seeding, Act = HTTP, Assert = response (status, code, message, no group data) and a DB
/// re-read (nothing changed).
/// </summary>
[Collection("IntegrationTestCollection")]
public class UnusableGroupCopyAccessTests : IntegrationTestBase
{
    private const string DomainCode = "resources_domain";
    private const string ForbiddenCode = "resources_forbidden";
    private const string GroupForbidden = "Access to this group is forbidden.";
    private const string GroupNotFound = "Group not found.";

    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;
    private readonly ResourcesResourceSchemaFactory _schemas;
    private readonly ResourcesResourcePropertyDefinitionFactory _definitions;
    private readonly ResourcesResourceInstanceFactory _instances;
    private readonly ResourcesResourcePropertyValueFactory _values;

    public UnusableGroupCopyAccessTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
        _schemas = new ResourcesResourceSchemaFactory(factory);
        _definitions = new ResourcesResourcePropertyDefinitionFactory(factory);
        _instances = new ResourcesResourceInstanceFactory(factory);
        _values = new ResourcesResourcePropertyValueFactory(factory);
    }

    private sealed record Scenario(
        Guid GroupId,
        ResourceSchema Schema,
        ResourcePropertyDefinition Definition,
        ResourceInstance Instance,
        ResourcesTestClient OwnerClient,
        ResourcesTestClient MemberClient)
    {
        /// <summary>Values that must never appear in a refused response.</summary>
        public string[] GroupData => new[]
        {
            Schema.Id.ToString(), Schema.Name, Instance.Id.ToString(), Instance.Name, Definition.Name,
        };
    }

    private sealed record Call(string Name, HttpResponseMessage Response, HttpStatusCode Status, string Code, string Message);

    /// <summary>
    /// A group with schema S (one property definition) and instance I. With <paramref name="deletedCopy"/>
    /// the group copy exists, names the owner and the member, and is marked deleted; otherwise there is none.
    /// </summary>
    private async Task<Scenario> SeedAsync(string prefix, bool deletedCopy)
    {
        var owner = await _users.CreateUserAsync($"{prefix}_owner@test.com");
        var member = await _users.CreateUserAsync($"{prefix}_member@test.com");
        var groupId = Guid.CreateVersion7();
        if (deletedCopy)
            await _groups.CreateGroupCopyAsync(groupId, owner.UserId, new[] { member.UserId }, version: 3, deleted: true);

        var schema = await _schemas.CreateResourceSchemaAsync(groupId, owner.UserId, "Kayaks", "Sea kayaks");
        var definition = await _definitions.CreateResourcePropertyDefinitionAsync(schema.Id, "Seats", PropertyDataType.Number);
        var instance = await _instances.CreateResourceInstanceAsync(schema, owner.UserId, "Kayak 1");
        await _values.CreateResourcePropertyValueAsync(instance.Id, definition.Id, "2");

        return new Scenario(groupId, schema, definition, instance,
            new ResourcesTestClient(Factory, owner),
            new ResourcesTestClient(Factory, member));
    }

    /// <summary>Every read of the group's data, with the answer Resources gives for an unknown group.</summary>
    private static async Task<IReadOnlyList<Call>> ReadGroupAsync(string who, ResourcesTestClient caller, Scenario s)
    {
        Call Refused(string name, HttpResponseMessage response)
            => new($"{who}: {name}", response, HttpStatusCode.Forbidden, ForbiddenCode, GroupForbidden);

        return new[]
        {
            Refused("GET /resources/schemas?groupId", await caller.GetResourceSchemasAsync(s.GroupId)),
            Refused("GET /resources/schemas/{id}", await caller.GetResourceSchemaAsync(s.Schema.Id)),
            Refused("GET /resources/instances?groupId", await caller.GetResourceInstancesAsync(groupId: s.GroupId)),
            Refused("GET /resources/instances?resourceSchemaId", await caller.GetResourceInstancesAsync(resourceSchemaId: s.Schema.Id)),
            Refused("GET /resources/instances/{id}", await caller.GetResourceInstanceAsync(s.Instance.Id)),
        };
    }

    /// <summary>Every write to the group's data by its owner, with the answer for an unknown group.</summary>
    private static async Task<IReadOnlyList<Call>> WriteGroupAsOwnerAsync(Scenario s)
    {
        var owner = s.OwnerClient;
        return new Call[]
        {
            new("POST /resources/schemas",
                await owner.CreateResourceSchemaAsync(s.GroupId, "New Schema"),
                HttpStatusCode.BadRequest, DomainCode, GroupNotFound),
            new("PUT /resources/schemas/{id}",
                await owner.UpdateResourceSchemaAsync(s.Schema.Id, "Renamed Schema"),
                HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may update a resource schema."),
            new("DELETE /resources/schemas/{id}",
                await owner.DeleteResourceSchemaAsync(s.Schema.Id),
                HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may delete a resource schema."),
            new("POST /resources/instances",
                await owner.CreateResourceInstanceAsync(s.Schema.Id, "New Instance",
                    propertyValues: new[] { new PropertyValueRequest(s.Definition.Id, "1") }),
                HttpStatusCode.BadRequest, DomainCode, GroupNotFound),
            new("PUT /resources/instances/{id}",
                await owner.UpdateResourceInstanceAsync(s.Instance.Id, "Renamed Instance",
                    propertyValues: new[] { new PropertyValueRequest(s.Definition.Id, "1") }),
                HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may update a resource instance."),
            new("DELETE /resources/instances/{id}",
                await owner.DeleteResourceInstanceAsync(s.Instance.Id),
                HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may delete a resource instance."),
        };
    }

    private static async Task AssertAnswersAsync(IEnumerable<Call> calls, Scenario s)
    {
        foreach (var call in calls)
        {
            var actual = await ErrorResponse.ReadAsync(call.Response);
            Assert.True(ErrorResponse.Is(actual, call.Status, call.Code, call.Message),
                $"{call.Name}: expected {(int)call.Status} {call.Code} \"{call.Message}\" " +
                $"but got {(int)actual.Status} {actual.Code} \"{actual.Message}\". Body: {actual.Raw}");
            await ResourcesResponseAssert.ContainsNoneOfAsync(call.Response, s.GroupData);
        }
    }

    private static async Task AssertGroupDataUnchangedAsync(Scenario s)
    {
        var db = s.OwnerClient;

        var schema = Assert.Single(await db.GetResourceSchemasByGroupFromDbAsync(s.GroupId));
        Assert.Equal(s.Schema.Id, schema.Id);
        Assert.Equal("Kayaks", schema.Name);
        Assert.Null(schema.DeletedAt);
        Assert.Equal(s.Definition.Id, Assert.Single(await db.GetResourcePropertyDefinitionsFromDbAsync(s.Schema.Id)).Id);

        var instance = Assert.Single(await db.GetResourceInstancesByGroupFromDbAsync(s.GroupId));
        Assert.Equal(s.Instance.Id, instance.Id);
        Assert.Equal("Kayak 1", instance.Name);
        Assert.Null(instance.DeletedAt);
        Assert.Equal("2", Assert.Single(await db.GetResourcePropertyValuesFromDbAsync(s.Instance.Id)).Value);
    }

    // Reads ----------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task ReadGroupResources_WhenGroupCopyIsMarkedDeleted_OwnerAndMemberGetUnknownGroupAnswer()
    {
        // Arrange
        var s = await SeedAsync("a14_deleted_reads", deletedCopy: true);

        // Act
        var asOwner = await ReadGroupAsync("owner", s.OwnerClient, s);
        var asMember = await ReadGroupAsync("member", s.MemberClient, s);

        // Assert
        await AssertAnswersAsync(asOwner.Concat(asMember), s);
    }

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task ReadGroupResources_WhenGroupHasNoCopy_OwnerAndMemberGetUnknownGroupAnswer()
    {
        // Arrange
        var s = await SeedAsync("a9_missing_reads", deletedCopy: false);
        Assert.Null(await s.OwnerClient.GetGroupCopyFromDbAsync(s.GroupId));

        // Act
        var asOwner = await ReadGroupAsync("owner", s.OwnerClient, s);
        var asMember = await ReadGroupAsync("member", s.MemberClient, s);

        // Assert
        await AssertAnswersAsync(asOwner.Concat(asMember), s);
    }

    // Writes ---------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task ChangeGroupResources_WhenGroupCopyIsMarkedDeleted_OwnerIsRefusedAndNothingChanges()
    {
        // Arrange
        var s = await SeedAsync("a14_deleted_writes", deletedCopy: true);

        // Act
        var calls = await WriteGroupAsOwnerAsync(s);

        // Assert — the answers of a group with no copy; the copy and the group's data are untouched
        await AssertAnswersAsync(calls, s);
        await AssertGroupDataUnchangedAsync(s);
        var copy = await s.OwnerClient.GetGroupCopyFromDbAsync(s.GroupId);
        Assert.NotNull(copy);
        Assert.True(copy.Data.Deleted);
        Assert.Equal(3, copy.Version);
    }

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task ChangeGroupResources_WhenGroupHasNoCopy_OwnerIsRefusedAndNothingChanges()
    {
        // Arrange
        var s = await SeedAsync("a9_missing_writes", deletedCopy: false);

        // Act
        var calls = await WriteGroupAsOwnerAsync(s);

        // Assert
        await AssertAnswersAsync(calls, s);
        await AssertGroupDataUnchangedAsync(s);
        Assert.Null(await s.OwnerClient.GetGroupCopyFromDbAsync(s.GroupId));
    }
}
