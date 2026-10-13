using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Modules.ManagementGroups.Core.Domain;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL.ReadModels;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.Infrastructure.Postgres;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;

public record CreateGroupResponse(Guid Id);

public class ManagementGroupsTestClient
{
    private readonly HttpClient _client;
    private readonly ThingsBooksyWebAppFactory _factory;

    public ManagementGroupsTestClient(ThingsBooksyWebAppFactory factory, AuthenticatedUser user)
    {
        _factory = factory;
        _client = user.Client;
    }

    // --- HTTP methods (Arrange / Act) ---

    public Task<HttpResponseMessage> CreateGroupAsync(string name, string? description = null)
        => _client.PostAsJsonAsync("/management-groups", new { Name = name, Description = description });

    public async Task<Guid> CreateGroupAndGetIdAsync(string name, string? description = null)
    {
        var response = await CreateGroupAsync(name, description);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<CreateGroupResponse>();
        return result!.Id;
    }

    public Task<HttpResponseMessage> GetGroupsAsync()
        => _client.GetAsync("/management-groups");

    public Task<HttpResponseMessage> GetGroupAsync(Guid id)
        => _client.GetAsync($"/management-groups/{id}");

    public Task<HttpResponseMessage> UpdateGroupAsync(Guid id, string name, string? description = null)
        => _client.PutAsJsonAsync($"/management-groups/{id}", new { Name = name, Description = description });

    public Task<HttpResponseMessage> DeleteGroupAsync(Guid id)
        => _client.DeleteAsync($"/management-groups/{id}");

    public Task<HttpResponseMessage> RestoreGroupAsync(Guid id)
        => _client.PostAsJsonAsync($"/management-groups/{id}/restore", new { });

    public Task<HttpResponseMessage> AddMemberAsync(Guid groupId, string email)
        => _client.PostAsJsonAsync($"/management-groups/{groupId}/members", new { Email = email });

    public Task<HttpResponseMessage> RemoveMemberAsync(Guid groupId, Guid userId)
        => _client.DeleteAsync($"/management-groups/{groupId}/members/{userId}");

    public Task<HttpResponseMessage> IsGroupNameAvailableAsync(string name)
        => _client.GetAsync($"/management-groups/name-available?name={Uri.EscapeDataString(name)}");

    public Task<HttpResponseMessage> GetGroupMembersAsync(Guid groupId, Guid? afterId = null, int? take = null)
    {
        var qs = new List<string>();
        if (afterId.HasValue) qs.Add($"afterId={afterId}");
        if (take.HasValue) qs.Add($"take={take}");
        var query = qs.Count > 0 ? "?" + string.Join("&", qs) : "";
        return _client.GetAsync($"/management-groups/{groupId}/members{query}");
    }

    // --- DB methods (Assert) ---

    internal async Task<ManagementGroup?> GetGroupFromDbAsync(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ManagementGroupsDbContext>();
        return await db.ManagementGroups
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == id);
    }

    internal async Task<List<GroupMember>> GetMembersFromDbAsync(Guid groupId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ManagementGroupsDbContext>();
        return await db.GroupMembers
            .Where(x => x.GroupId == groupId)
            .ToListAsync();
    }

    /// <summary>The user copy (ReadModel&lt;UserData&gt;, story 017 FR-007) whose e-mail is <paramref name="email"/>.</summary>
    internal async Task<UserReadModel?> GetUserCopyFromDbAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ManagementGroupsDbContext>();
        // Filtered in memory: the e-mail lives inside the jsonb Data column.
        var copies = await db.UserCopies.AsNoTracking().ToListAsync();
        return copies.FirstOrDefault(x => string.Equals(x.Data.Email, email, StringComparison.OrdinalIgnoreCase));
    }

    internal async Task<UserReadModel?> GetUserCopyFromDbAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ManagementGroupsDbContext>();
        return await db.UserCopies.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
    }

    // --- Resources group copy (ReadModel<GroupState>) — read through the Resources module's own
    //     DbContext by ModuleDataAccess, no cross-module type import ---

    internal Task<ReadModelRow<GroupState>?> GetResourcesGroupCopyAsync(Guid groupId)
        => new ModuleDataAccess(_factory.Services).GetGroupCopyAsync(groupId);

    internal async Task<bool> ResourcesGroupCopyExistsAsync(Guid groupId)
        => await GetResourcesGroupCopyAsync(groupId) is not null;

    internal async Task<bool> ResourcesGroupCopyDeletedAsync(Guid groupId)
        => await GetResourcesGroupCopyAsync(groupId) is { Data.Deleted: true };

    internal async Task<bool> ResourcesGroupCopyHasMemberAsync(Guid groupId, Guid userId)
        => await GetResourcesGroupCopyAsync(groupId) is { } copy && copy.Data.MemberIds.Contains(userId);

    internal async Task<bool> ResourcesGroupCopyLacksMemberAsync(Guid groupId, Guid userId)
        => await GetResourcesGroupCopyAsync(groupId) is { } copy && !copy.Data.MemberIds.Contains(userId);

    // --- Resources schema DB helpers (raw SQL on the Resources schema — no cross-module type import) ---

    internal async Task<bool> ResourcesAllResourceSchemasDeletedAsync(Guid groupId)
    {
        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            """SELECT COUNT(1) FROM resources.resource_schemas WHERE "GroupId" = @groupId""",
            connection);
        cmd.Parameters.AddWithValue("groupId", groupId);
        var count = (long)(await cmd.ExecuteScalarAsync())!;
        return count == 0;
    }

    internal async Task<bool> ResourcesAllResourceInstancesSoftDeletedAsync(Guid groupId)
    {
        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            """SELECT COUNT(1) FROM resources.resource_instances WHERE "GroupId" = @groupId AND "DeletedAt" IS NULL""",
            connection);
        cmd.Parameters.AddWithValue("groupId", groupId);
        var count = (long)(await cmd.ExecuteScalarAsync())!;
        return count == 0;
    }

    internal async Task<int> ResourcesResourceInstanceCountAsync(Guid groupId)
    {
        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            """SELECT COUNT(1) FROM resources.resource_instances WHERE "GroupId" = @groupId""",
            connection);
        cmd.Parameters.AddWithValue("groupId", groupId);
        return (int)(long)(await cmd.ExecuteScalarAsync())!;
    }

    private string GetConnectionString()
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider
            .GetRequiredService<IOptions<PostgresOptions>>().Value.ConnectionString;
    }
}
