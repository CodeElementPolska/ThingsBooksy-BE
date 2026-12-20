using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using ThingsBooksy.Shared.IntegrationTests.Clients;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Clients;

/// <summary>
/// The ManagementGroups restore endpoint, used to trigger GroupRestored (story 017, AC-16). It belongs
/// with the other ManagementGroups calls of <see cref="ResourcesTestClient"/>, whose file is frozen as a
/// blind-pass acceptance file.
/// </summary>
public static class ResourcesGroupRestoreCalls
{
    public static Task<HttpResponseMessage> RestoreGroupAsync(this AuthenticatedUser caller, Guid groupId)
        => caller.Client.PostAsJsonAsync($"/management-groups/{groupId}/restore", new { });
}
