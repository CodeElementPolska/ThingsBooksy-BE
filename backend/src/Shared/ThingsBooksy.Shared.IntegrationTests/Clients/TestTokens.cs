using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ThingsBooksy.Shared.Infrastructure.Auth;

namespace ThingsBooksy.Shared.IntegrationTests.Clients;

/// <summary>
/// Signed-in callers for any host of the application (the shared fixture or a second host): a JWT
/// built from the host's own <see cref="AuthOptions"/>, the same way the module user factories do.
/// It creates no data; seed the user copies the test needs separately.
/// </summary>
public static class TestTokens
{
    public static AuthenticatedUser SignedIn(WebApplicationFactory<Program> host, Guid userId, string email)
    {
        using var scope = host.Services.CreateScope();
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

        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));

        return new AuthenticatedUser(client, userId, email);
    }
}
