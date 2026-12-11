using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace GameVerse.Api;

public static partial class Auth
{
    [GeneratedRegex("^[a-zA-Z0-9_]{3,24}$")]
    private static partial Regex UsernamePattern();

    public static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public static object Profile(AppUser user) => new { user.Id, user.Username, user.Email, user.Role };

    public static void MapAuth(this WebApplication app)
    {
        app.MapPost("/api/auth/register", async (RegisterRequest request, GameDb db, IConfiguration config) =>
        {
            var email = request.Email?.Trim().ToLowerInvariant() ?? "";
            var name = request.Username?.Trim() ?? "";
            if (!UsernamePattern().IsMatch(name))
                throw new GameException("Username must be 3-24 letters, numbers or underscores.");
            if (email.Length > 254 || !MailAddress.TryCreate(email, out var address) || address.Address != email)
                throw new GameException("Enter a valid email address.");
            if (request.Password is null || request.Password.Length is < 10 or > 128)
                throw new GameException("Password must contain 10-128 characters.");
            var user = new AppUser { Email = email, Username = name, NormalizedUsername = name.ToUpperInvariant() };
            user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, request.Password);
            db.Users.Add(user);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            { throw new GameException("That email or username is already registered.", 409); }
            return Results.Ok(Session(user, config));
        }).RequireRateLimiting("auth");

        app.MapPost("/api/auth/login", async (LoginRequest request, GameDb db, IConfiguration config) =>
        {
            var email = request.Email?.Trim().ToLowerInvariant() ?? "";
            if (request.Password is null || request.Password.Length > 128)
                throw new GameException("Invalid email or password.", 401);
            var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email);
            if (user is null || new PasswordHasher<AppUser>().VerifyHashedPassword(user, user.PasswordHash, request.Password)
                == PasswordVerificationResult.Failed)
                throw new GameException("Invalid email or password.", 401);
            return Results.Ok(Session(user, config));
        }).RequireRateLimiting("auth");

        app.MapGet("/api/me", async (ClaimsPrincipal principal, GameDb db) =>
            Profile(await db.Users.SingleAsync(x => x.Id == UserId(principal)))).RequireAuthorization();
    }

    private static object Session(AppUser user, IConfiguration config)
    {
        var expires = DateTime.UtcNow.AddHours(8);
        var token = new JwtSecurityToken(
            issuer: "gameverse", audience: "gameverse",
            claims: [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Role, user.Role)],
            expires: expires,
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!)),
                SecurityAlgorithms.HmacSha256));
        return new { token = new JwtSecurityTokenHandler().WriteToken(token), expiresAt = expires, user = Profile(user) };
    }
}
