using System.Security.Claims;
using Wardrobe.Api.Services;

namespace Wardrobe.Api;

public static partial class Endpoints
{
    /// <summary>Swaps a still-valid token for a fresh one, so a phone in regular use never gets logged out.</summary>
    public static void MapRefreshEndpoint(this WebApplication app)
    {
        app.MapPost("/auth/refresh", async (ClaimsPrincipal p, UserStore users, TokenService tokens) =>
        {
            var user = await users.FindAsync(CurrentUser(p));
            if (user == null) return Results.Unauthorized();
            var (token, expires) = tokens.Create(user);
            return Results.Ok(new TokenResponse(user.Username, token, expires));
        })
        .WithTags("Account")
        .RequireAuthorization()
        .WithSummary("Get a new token in exchange for a valid one")
        .Produces<TokenResponse>();
    }
}
