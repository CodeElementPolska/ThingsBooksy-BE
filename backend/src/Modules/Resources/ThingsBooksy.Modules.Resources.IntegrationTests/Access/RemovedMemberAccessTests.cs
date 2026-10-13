using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.Core.Domain;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Access;

/// <summary>
/// Story 017, user story 3 — access to a group's resources follows membership.
///
/// - AC-8: after the owner removes a member and the removal has been delivered to Resources, every
///   Resources call of the removed person on the group's data gives exactly the "never-member" response
///   of the spec's access baseline (rows 1-11: status, code, message), the same response a signed-in
///   user who has never been a member gets for the same call.
/// - AC-12: in normal operation, 10 s after the removal the removed person gets those responses.
/// - AC-13: the removal deletes and changes nothing; every schema and instance of the group stays
///   visible to the owner and to the remaining members.
///
/// Arrange = EF seeding (the group in ManagementGroups and its Resources copy at the same version, a
/// schema with a property definition, an instance with a value). Every test starts with a positive
/// control — the member reads the group (200) before the removal — which proves the access check reads
/// the copy. Act = <c>DELETE /management-groups/{id}/members/{memberId}</c> by the owner. Assert = HTTP
/// responses and a DB re-read.
/// </summary>
[Collection("IntegrationTestCollection")]
public class RemovedMemberAccessTests : IntegrationTestBase
{
    private const string DomainCode = "resources_domain";
    private const string ForbiddenCode = "resources_forbidden";
    private const string GroupForbidden = "Access to this group is forbidden.";

    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;
    private readonly ResourcesResourceSchemaFactory _schemas;
    private readonly ResourcesResourcePropertyDefinitionFactory _definitions;
    private readonly ResourcesResourceInstanceFactory _instances;
    private readonly ResourcesResourcePropertyValueFactory _values;

    public RemovedMemberAccessTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
        _schemas = new ResourcesResourceSchemaFactory(factory);
        _definitions = new ResourcesResourcePropertyDefinitionFactory(factory);
        _instances = new ResourcesResourceInstanceFactory(factory);
        _values = new ResourcesResourcePropertyValueFactory(factory);
    }

    /// <summary>
    /// Group G of its owner with two members (the one to be removed and one who remains), schema S with
    /// one property definition, instance I of S with a value; a never-member who is signed in.
    /// </summary>
    private sealed record Scenario(
        AuthenticatedUser Owner,
        AuthenticatedUser Removed,
        AuthenticatedUser Remaining,
        AuthenticatedUser NeverMember,
        SeededManagementGroup Group,
        ResourceSchema Schema,
        ResourcePropertyDefinition Definition,
        ResourceInstance Instance,
        ResourcesTestClient OwnerClient,
        ResourcesTestClient RemovedClient,
        ResourcesTestClient RemainingClient,
        ResourcesTestClient NeverMemberClient)
    {
        public Guid GroupId => Group.GroupId;

        /// <summary>Values that must never appear in a refused response.</summary>
        public string[] GroupData => new[]
        {
            Schema.Id.ToString(), Schema.Name, Instance.Id.ToString(), Instance.Name, Definition.Name,
        };
    }

    /// <summary>One call of the access baseline and the never-member response the spec fixes for it.</summary>
    private sealed record BaselineRow(string Row, HttpStatusCode Status, string Code, string Message);

    private static readonly BaselineRow[] NeverMemberBaseline =
    {
        new("1 GET /resources/schemas?groupId", HttpStatusCode.Forbidden, ForbiddenCode, GroupForbidden),
        new("2 GET /resources/schemas/{id}", HttpStatusCode.Forbidden, ForbiddenCode, GroupForbidden),
        new("3 GET /resources/instances?groupId", HttpStatusCode.Forbidden, ForbiddenCode, GroupForbidden),
        new("3 GET /resources/instances?resourceSchemaId", HttpStatusCode.Forbidden, ForbiddenCode, GroupForbidden),
        new("3 GET /resources/instances?groupId&resourceSchemaId", HttpStatusCode.Forbidden, ForbiddenCode, GroupForbidden),
        new("4 GET /resources/instances (no filter)", HttpStatusCode.BadRequest, DomainCode, "Either GroupId or ResourceSchemaId must be provided."),
        new("5 GET /resources/instances/{id}", HttpStatusCode.Forbidden, ForbiddenCode, GroupForbidden),
        new("6 POST /resources/schemas", HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may create a resource schema."),
        new("7 PUT /resources/schemas/{id}", HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may update a resource schema."),
        new("8 DELETE /resources/schemas/{id}", HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may delete a resource schema."),
        new("9 POST /resources/instances", HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may create a resource instance."),
        new("10 PUT /resources/instances/{id}", HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may update a resource instance."),
        new("11 DELETE /resources/instances/{id}", HttpStatusCode.Forbidden, ForbiddenCode, "Only the group owner may delete a resource instance."),
    };

    private async Task<Scenario> SeedAsync(string prefix)
    {
        var owner = await _users.CreateUserAsync($"{prefix}_owner@test.com");
        var removed = await _users.CreateUserAsync($"{prefix}_removed@test.com");
        var remaining = await _users.CreateUserAsync($"{prefix}_remaining@test.com");
        var neverMember = await _users.CreateUserAsync($"{prefix}_nevermember@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, $"{prefix} Group", removed, remaining);

        var schema = await _schemas.CreateResourceSchemaAsync(group.GroupId, owner.UserId, "Canoes", "River canoes");
        var definition = await _definitions.CreateResourcePropertyDefinitionAsync(schema.Id, "Paddles", PropertyDataType.Number, isRequired: true);
        var instance = await _instances.CreateResourceInstanceAsync(schema, owner.UserId, "Canoe 1");
        await _values.CreateResourcePropertyValueAsync(instance.Id, definition.Id, "2");

        return new Scenario(owner, removed, remaining, neverMember, group, schema, definition, instance,
            new ResourcesTestClient(Factory, owner),
            new ResourcesTestClient(Factory, removed),
            new ResourcesTestClient(Factory, remaining),
            new ResourcesTestClient(Factory, neverMember));
    }

    /// <summary>
    /// Positive control: before the removal the member reads the group (rows 1, 2, 3 and 5 answer 200),
    /// so the later refusals come from the removal and not from a copy that is never read.
    /// </summary>
    private static async Task AssertMemberReadsGroupAsync(Scenario s)
    {
        var reads = new (string Row, HttpResponseMessage Response)[]
        {
            ("1", await s.RemovedClient.GetResourceSchemasAsync(s.GroupId)),
            ("2", await s.RemovedClient.GetResourceSchemaAsync(s.Schema.Id)),
            ("3", await s.RemovedClient.GetResourceInstancesAsync(groupId: s.GroupId)),
            ("5", await s.RemovedClient.GetResourceInstanceAsync(s.Instance.Id)),
        };

        foreach (var (row, response) in reads)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK,
                $"Positive control: before the removal the member must read the group (row {row}), got {(int)response.StatusCode}. Body: {body}");
        }
    }

    /// <summary>The 11 calls of the access baseline (row 3 in its three filter forms), in table order.</summary>
    private static async Task<IReadOnlyList<HttpResponseMessage>> CallBaselineAsync(ResourcesTestClient caller, Scenario s)
        => new[]
        {
            await caller.GetResourceSchemasAsync(s.GroupId),
            await caller.GetResourceSchemaAsync(s.Schema.Id),
            await caller.GetResourceInstancesAsync(groupId: s.GroupId),
            await caller.GetResourceInstancesAsync(resourceSchemaId: s.Schema.Id),
            await caller.GetResourceInstancesAsync(resourceSchemaId: s.Schema.Id, groupId: s.GroupId),
            await caller.GetResourceInstancesAsync(),
            await caller.GetResourceInstanceAsync(s.Instance.Id),
            await caller.CreateResourceSchemaAsync(s.GroupId, "Caller Schema"),
            await caller.UpdateResourceSchemaAsync(s.Schema.Id, "Caller Rename"),
            await caller.DeleteResourceSchemaAsync(s.Schema.Id),
            await caller.CreateResourceInstanceAsync(s.Schema.Id, "Caller Canoe",
                propertyValues: new[] { new PropertyValueRequest(s.Definition.Id, "3") }),
            await caller.UpdateResourceInstanceAsync(s.Instance.Id, "Caller Canoe Rename",
                propertyValues: new[] { new PropertyValueRequest(s.Definition.Id, "4") }),
            await caller.DeleteResourceInstanceAsync(s.Instance.Id),
        };

    /// <summary>
    /// Every call of the removed person gives the spec's never-member response (status, code, message),
    /// carries no data of the group, and equals what the never-member gets for the same call.
    /// </summary>
    private static async Task AssertNeverMemberResponsesAsync(Scenario s)
    {
        var removed = await CallBaselineAsync(s.RemovedClient, s);
        var neverMember = await CallBaselineAsync(s.NeverMemberClient, s);

        for (var i = 0; i < NeverMemberBaseline.Length; i++)
        {
            var row = NeverMemberBaseline[i];
            var actual = await ErrorResponse.ReadAsync(removed[i]);
            var reference = await ErrorResponse.ReadAsync(neverMember[i]);

            Assert.True(ErrorResponse.Is(actual, row.Status, row.Code, row.Message),
                $"Row {row.Row}: the removed member must get {(int)row.Status} {row.Code} \"{row.Message}\" " +
                $"but got {(int)actual.Status} {actual.Code} \"{actual.Message}\". Body: {actual.Raw}");
            Assert.True(actual.Status == reference.Status && actual.Code == reference.Code && actual.Message == reference.Message,
                $"Row {row.Row}: the removed member got {(int)actual.Status} {actual.Code} \"{actual.Message}\" but a never-member gets " +
                $"{(int)reference.Status} {reference.Code} \"{reference.Message}\".");
            foreach (var value in s.GroupData)
                Assert.DoesNotContain(value, actual.Raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Waits until the removal has been delivered to Resources (the removed person is refused a read).</summary>
    private static async Task<bool> WaitUntilRemovalDeliveredAsync(Scenario s)
        => await Eventually.WaitUntilAsync(async () =>
            await s.RemovedClient.IsRefusedReadingGroupAsync(s.GroupId)
            && await s.RemovedClient.GroupCopyLacksMemberAsync(s.GroupId, s.Removed.UserId));

    // AC-8 -----------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-8")]
    public async Task RemoveMember_WhenRemovalDelivered_RemovedMemberGetsNeverMemberResponseOnEveryResourcesCall()
    {
        // Arrange
        var s = await SeedAsync("a8_removed");
        await AssertMemberReadsGroupAsync(s);

        // Act
        var remove = await s.OwnerClient.RemoveMemberAsync(s.GroupId, s.Removed.UserId);
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        // Assert — the removal reaches Resources
        Assert.True(await WaitUntilRemovalDeliveredAsync(s),
            "The removal was never delivered to Resources: the removed member can still read the group's resources.");

        // Assert — every call gives the never-member response of the baseline
        await AssertNeverMemberResponsesAsync(s);

        // Assert — the refused writes changed nothing
        var schema = await s.OwnerClient.GetResourceSchemaFromDbAsync(s.Schema.Id);
        Assert.NotNull(schema);
        Assert.Equal("Canoes", schema.Name);
        Assert.Null(schema.DeletedAt);
        Assert.Equal(new[] { s.Schema.Id }, (await s.OwnerClient.GetResourceSchemasByGroupFromDbAsync(s.GroupId)).Select(x => x.Id).ToArray());
        var instance = await s.OwnerClient.GetResourceInstanceFromDbAsync(s.Instance.Id);
        Assert.NotNull(instance);
        Assert.Equal("Canoe 1", instance.Name);
        Assert.Null(instance.DeletedAt);
        Assert.Equal(new[] { s.Instance.Id }, (await s.OwnerClient.GetResourceInstancesByGroupFromDbAsync(s.GroupId)).Select(x => x.Id).ToArray());
    }

    // AC-12 ----------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-12")]
    public async Task RemoveMember_InNormalOperation_RemovedMemberGetsNeverMemberResponsesTenSecondsAfterRemoval()
    {
        // Arrange
        var s = await SeedAsync("a12_bound");
        await AssertMemberReadsGroupAsync(s);

        // Act
        var clock = Stopwatch.StartNew();
        var remove = await s.OwnerClient.RemoveMemberAsync(s.GroupId, s.Removed.UserId);
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        // Assert — once the upper bound (10 s, DEC-6) has passed since the removal, every call gives the
        // never-member response
        var remaining = Eventually.DeliveryWindow - clock.Elapsed;
        if (remaining > TimeSpan.Zero)
            await Task.Delay(remaining);

        await AssertNeverMemberResponsesAsync(s);

        var copy = await s.OwnerClient.GetGroupCopyFromDbAsync(s.GroupId);
        Assert.NotNull(copy);
        Assert.DoesNotContain(s.Removed.UserId, copy.Data.MemberIds);
    }

    // AC-13 ----------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-13")]
    public async Task RemoveMember_WhenRemovalDelivered_KeepsEverySchemaAndInstanceUnchangedAndVisibleToOwnerAndRemainingMembers()
    {
        // Arrange
        var s = await SeedAsync("a13_keep");
        await AssertMemberReadsGroupAsync(s);
        var schemaBefore = await s.OwnerClient.GetResourceSchemaFromDbAsync(s.Schema.Id);
        var definitionsBefore = await s.OwnerClient.GetResourcePropertyDefinitionsFromDbAsync(s.Schema.Id);
        var instanceBefore = await s.OwnerClient.GetResourceInstanceFromDbAsync(s.Instance.Id);
        var valuesBefore = await s.OwnerClient.GetResourcePropertyValuesFromDbAsync(s.Instance.Id);
        Assert.NotNull(schemaBefore);
        Assert.NotNull(instanceBefore);

        // Act
        var remove = await s.OwnerClient.RemoveMemberAsync(s.GroupId, s.Removed.UserId);
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        Assert.True(await WaitUntilRemovalDeliveredAsync(s),
            "The removal was never delivered to Resources: the removed member can still read the group's resources.");

        // Assert — nothing of the group was deleted or changed
        var schemas = await s.OwnerClient.GetResourceSchemasByGroupFromDbAsync(s.GroupId);
        var schema = Assert.Single(schemas);
        Assert.Equal(s.Schema.Id, schema.Id);
        Assert.Equal(schemaBefore.Name, schema.Name);
        Assert.Equal(schemaBefore.Description, schema.Description);
        Assert.Equal(schemaBefore.UpdatedAt, schema.UpdatedAt);
        Assert.Null(schema.DeletedAt);

        var definitions = await s.OwnerClient.GetResourcePropertyDefinitionsFromDbAsync(s.Schema.Id);
        Assert.Equal(
            definitionsBefore.Select(d => (d.Id, d.Name, d.DataType, d.IsRequired)).OrderBy(d => d.Id),
            definitions.Select(d => (d.Id, d.Name, d.DataType, d.IsRequired)).OrderBy(d => d.Id));

        var instances = await s.OwnerClient.GetResourceInstancesByGroupFromDbAsync(s.GroupId);
        var instance = Assert.Single(instances);
        Assert.Equal(s.Instance.Id, instance.Id);
        Assert.Equal(instanceBefore.Name, instance.Name);
        Assert.Equal(instanceBefore.OwnerId, instance.OwnerId);
        Assert.Equal(instanceBefore.UpdatedAt, instance.UpdatedAt);
        Assert.Null(instance.DeletedAt);

        var values = await s.OwnerClient.GetResourcePropertyValuesFromDbAsync(s.Instance.Id);
        Assert.Equal(
            valuesBefore.Select(v => (v.Id, v.PropertyDefinitionId, v.Value)).OrderBy(v => v.Id),
            values.Select(v => (v.Id, v.PropertyDefinitionId, v.Value)).OrderBy(v => v.Id));

        // Assert — the copy keeps the owner and the remaining member
        var copy = await s.OwnerClient.GetGroupCopyFromDbAsync(s.GroupId);
        Assert.NotNull(copy);
        Assert.False(copy.Data.Deleted);
        Assert.Equal(s.Owner.UserId, copy.Data.OwnerId);
        Assert.Equal(new[] { s.Remaining.UserId }, copy.Data.MemberIds.ToArray());

        // Assert — still visible to the owner and to the remaining member
        foreach (var (who, client) in new[] { ("owner", s.OwnerClient), ("remaining member", s.RemainingClient) })
        {
            var list = await ResourcesResponseAssert.OkJsonAsync(await client.GetResourceSchemasAsync(s.GroupId));
            Assert.True(list.EnumerateArray().Any(e => ResourcesResponseAssert.GetGuid(e, "id") == s.Schema.Id),
                $"The {who} no longer sees schema {s.Schema.Id}. JSON: {list.GetRawText()}");

            await ResourcesResponseAssert.OkJsonAsync(await client.GetResourceSchemaAsync(s.Schema.Id));

            var page = await ResourcesResponseAssert.OkJsonAsync(await client.GetResourceInstancesAsync(groupId: s.GroupId));
            Assert.Contains(ResourcesResponseAssert.Items(page), e => ResourcesResponseAssert.GetGuid(e, "id") == s.Instance.Id);

            var single = await ResourcesResponseAssert.OkJsonAsync(await client.GetResourceInstanceAsync(s.Instance.Id));
            Assert.Equal(s.Instance.Id, ResourcesResponseAssert.GetGuid(single, "id"));
        }
    }
}
