using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Google.Cloud.Storage.V1;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Wardrobe.Api;
using Wardrobe.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ---------- configuration ----------
var auth = builder.Configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
// secrets created from a shell often end with a newline
auth.JwtSecret = auth.JwtSecret.Trim();
auth.InviteCode = auth.InviteCode.Trim();
if (auth.JwtSecret.Length < 32)
    throw new InvalidOperationException("Auth:JwtSecret must be at least 32 characters (set the Auth__JwtSecret environment variable).");
builder.Services.AddSingleton(auth);

// Storage:Bucket set -> Google Cloud Storage, otherwise a local folder (for development)
var bucket = builder.Configuration["Storage:Bucket"];
if (!string.IsNullOrWhiteSpace(bucket))
    builder.Services.AddSingleton<IBlobStore>(_ => new GcsBlobStore(StorageClient.Create(), bucket));
else
{
    var folder = Path.GetFullPath(builder.Configuration["Storage:LocalPath"] ?? "App_Data", builder.Environment.ContentRootPath);
    builder.Services.AddSingleton<IBlobStore>(new LocalBlobStore(folder));
}
builder.Services.AddSingleton<UserStore>();
builder.Services.AddSingleton<TokenService>();

// ---------- authentication ----------
JwtSecurityTokenHandler.DefaultMapInboundClaims = false;
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = TokenService.Issuer,
            ValidAudience = TokenService.Issuer,
            IssuerSigningKey = TokenService.KeyFrom(auth.JwtSecret),
            NameClaimType = JwtRegisteredClaimNames.Sub,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
        o.Events = new JwtBearerEvents
        {
            // a password change invalidates every token issued before it
            OnTokenValidated = async ctx =>
            {
                var users = ctx.HttpContext.RequestServices.GetRequiredService<UserStore>();
                var name = ctx.Principal?.Identity?.Name;
                var user = name == null ? null : await users.FindAsync(name);
                if (user == null || user.SecurityStamp != ctx.Principal!.FindFirstValue(TokenService.StampClaim))
                    ctx.Fail("Token is no longer valid.");
            },
        };
    });
builder.Services.AddAuthorization();

// brute-force protection for login/register: 10 attempts per minute per client
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim()
            ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

// ---------- Swagger ----------
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Wardrobe API",
        Version = "v1",
        Description = "Backup and restore for the Wardrobe app. Log in with /auth/login, then press Authorize and paste the token.",
    });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
    });
    c.AddSecurityRequirement(doc => new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] });
});

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c => c.DocumentTitle = "Wardrobe API");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
app.MapGet("/healthz", () => Results.Ok("ok")).ExcludeFromDescription();
app.MapAuthEndpoints();
app.MapRefreshEndpoint();
app.MapDataEndpoints();

app.Run();
