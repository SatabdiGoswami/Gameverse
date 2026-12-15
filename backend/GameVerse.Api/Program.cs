using System.Text;
using System.Threading.RateLimiting;
using GameVerse.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Prometheus;
using Serilog;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["Logging:FileDirectory"] is { Length: > 0 } logDirectory)
{
    builder.Services.AddSerilog((_, logger) => logger.ReadFrom.Configuration(builder.Configuration)
        .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
        .WriteTo.Console()
        .WriteTo.File(new CompactJsonFormatter(), Path.Combine(logDirectory, "api-.json"),
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7,
            fileSizeLimitBytes: 10 * 1024 * 1024, rollOnFileSizeLimit: true));
}
builder.Services.AddDbContextFactory<GameDb>((services, options) => options.UseNpgsql(
    services.GetRequiredService<IConfiguration>().GetConnectionString("GameVerse")
        ?? throw new InvalidOperationException("Set ConnectionStrings__GameVerse to your PostgreSQL connection string.")));

if (args.Contains("--migrate") || args.Contains("--seed-demo") || args.Contains("--promote-admin"))
{
    using var commandApp = builder.Build();
    await using var db = await commandApp.Services.GetRequiredService<IDbContextFactory<GameDb>>().CreateDbContextAsync();
    if (args.Contains("--migrate")) await db.Database.MigrateAsync();
    if (args.Contains("--seed-demo")) await DemoQuestions.Seed(db);
    var promote = Array.IndexOf(args, "--promote-admin");
    if (promote >= 0)
    {
        if (promote + 1 >= args.Length) throw new InvalidOperationException("Supply an existing user's email after --promote-admin.");
        var email = args[promote + 1].Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email)
            ?? throw new InvalidOperationException("Register this user first.");
        user.Role = "Admin";
        await db.SaveChangesAsync();
        Console.WriteLine("Administrator granted. Sign in again to obtain a new token.");
    }
    return;
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    var key = builder.Configuration["Jwt:Key"]
        ?? throw new InvalidOperationException("Set Jwt__Key to a random secret of at least 32 bytes.");
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = "gameverse", ValidateAudience = true, ValidAudience = "gameverse",
        ValidateLifetime = true, ValidateIssuerSigningKey = true, ClockSkew = TimeSpan.FromSeconds(5),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.Request.Path.StartsWithSegments("/hubs/game"))
                context.Token = context.Request.Query["access_token"];
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 4096);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<GameService>();
builder.Services.AddSingleton<IHintService, HintService>();
builder.Services.AddHostedService<GameTicker>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.OnRejected = async (context, token) =>
        await context.HttpContext.Response.WriteAsJsonAsync(new { detail = "Too many attempts. Try again in a minute." }, token);
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);
var app = builder.Build();
if (app.Configuration["Jwt:Key"] is not { } signingKey || Encoding.UTF8.GetByteCount(signingKey) < 32)
    throw new InvalidOperationException("Set Jwt__Key to a random secret of at least 32 bytes.");
if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("GameVerse")))
    throw new InvalidOperationException("Set ConnectionStrings__GameVerse to your PostgreSQL connection string.");
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Request-Id"] = context.TraceIdentifier;
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    if (context.Request.Path.StartsWithSegments("/api")) context.Response.Headers.CacheControl = "no-store";
    try { await next(context); }
    catch (GameException ex)
    {
        app.Logger.LogWarning("Request {RequestId} rejected: {Reason}", context.TraceIdentifier, ex.Message);
        context.Response.StatusCode = ex.Status;
        await context.Response.WriteAsJsonAsync(new { detail = ex.Message, requestId = context.TraceIdentifier });
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Request {RequestId} failed", context.TraceIdentifier);
        context.Response.StatusCode = 500;
        await context.Response.WriteAsJsonAsync(new { detail = "An unexpected error occurred. Please retry.", requestId = context.TraceIdentifier });
    }
});
app.UseRouting();
app.UseHttpMetrics();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapAuth();
app.MapGame();
app.MapAdmin();
app.MapHub<GameHub>("/hubs/game", options => options.CloseOnAuthenticationExpiration = true);
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.MapGet("/ready", async (GameDb db) =>
    await db.Database.CanConnectAsync() ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503));
app.MapMetrics();
app.Run();

public partial class Program;
