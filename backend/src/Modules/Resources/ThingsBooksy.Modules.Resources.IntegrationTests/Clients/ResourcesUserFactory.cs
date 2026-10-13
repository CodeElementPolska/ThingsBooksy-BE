using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ThingsBooksy.Shared.Infrastructure.Auth;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Clients;

/// <summary>
/// Creates authenticated users for Resources integration tests by seeding the ManagementGroups user
/// copy (through <see cref="ModuleDataAccess"/>, no cross-module type import) and generating a valid
/// JWT — no compile-time dependency on Users or ManagementGroups types.
/// </summary>
public sealed class ResourcesUserFactory
{
    private readonly ThingsBooksyWebAppFactory _factory;

    public ResourcesUserFactory(ThingsBooksyWebAppFactory factory)
    {
        _factory = factory;
    }

    public async Task<AuthenticatedUser> CreateUserAsync(string email)
    {
        var userId = Guid.CreateVersion7();

        // The ManagementGroups user copy (ReadModel<UserData>, story 017 FR-007) is seeded through the
        // ManagementGroups module's own DbContext and Upsert factory, without importing its types.
        await new ModuleDataAccess(_factory.Services).SeedUserCopyAsync(userId, email);

        using var scope = _factory.Services.CreateScope();
        var authOptions = scope.ServiceProvider.GetRequiredService<IOptions<AuthOptions>>().Value;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(authOptions.Jwt.IssuerSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, userId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            new(JwtRegisteredClaimNames.Aud, authOptions.Jwt.Audience),
            new(ClaimTypes.Role, "user"),
        };

        var token = new JwtSecurityToken(
            issuer: authOptions.Jwt.Issuer,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenString);

        return new AuthenticatedUser(client, userId, email);
    }
}
