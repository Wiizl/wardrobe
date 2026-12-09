using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Wardrobe.Api.Services;

public class AuthOptions
{
    /// <summary>At least 32 random characters. Set with the Auth__JwtSecret environment variable (Secret Manager on Cloud Run).</summary>
    public string JwtSecret { get; set; } = "";
    /// <summary>Needed to create an account, so strangers can't register. Empty = registration closed.</summary>
    public string InviteCode { get; set; } = "";
    public int TokenDays { get; set; } = 180;
}

public class TokenService(AuthOptions options)
{
    public const string Issuer = "wardrobe-api";
    public const string StampClaim = "stamp";

    public static SymmetricSecurityKey KeyFrom(string secret) => new(Encoding.UTF8.GetBytes(secret));

    public (string token, DateTimeOffset expiresAt) Create(UserRecord user)
    {
        var expires = DateTimeOffset.UtcNow.AddDays(options.TokenDays);
        var jwt = new JwtSecurityToken(
            issuer: Issuer,
            audience: Issuer,
            claims: [new Claim(JwtRegisteredClaimNames.Sub, user.Username), new Claim(StampClaim, user.SecurityStamp)],
            expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(KeyFrom(options.JwtSecret), SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(jwt), expires);
    }
}
