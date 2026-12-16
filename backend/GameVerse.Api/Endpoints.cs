using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace GameVerse.Api;

public static class Endpoints
{
    public static void MapGame(this WebApplication app)
    {
        app.MapGet("/api/categories", async (GameDb db) => await db.Categories.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Name, x.Description, questionCount = db.Questions.Count(q => q.CategoryId == x.Id) }).ToListAsync());
        app.MapGet("/api/stats", async (GameDb db) => new
        {
            players = await db.Users.CountAsync(), questions = await db.Questions.CountAsync(),
            gamesPlayed = await db.Rooms.CountAsync(x => x.Status == "Finished"),
            activeRooms = await db.Rooms.CountAsync(x => x.Status == "Question" || x.Status == "Reveal")
        });
        app.MapGet("/api/leaderboard", async (string? period, GameDb db) =>
        {
            if (period is not (null or "all" or "week")) throw new GameException("Period must be all or week.");
            var since = period == "week" ? DateTimeOffset.UtcNow.AddDays(-7) : DateTimeOffset.MinValue;
            return await db.Players.Where(x => x.Room.Status == "Finished" && x.Room.FinishedAt >= since)
                .GroupBy(x => new { x.UserId, x.User.Username })
                .Select(g => new { g.Key.UserId, g.Key.Username, totalPoints = g.Sum(x => x.Score), gamesPlayed = g.Count(),
                    wins = g.Count(x => x.Score == x.Room.Players.Max(p => p.Score)) })
                .OrderByDescending(x => x.totalPoints).ThenBy(x => x.Username).Take(100).ToListAsync();
        });
        var rooms = app.MapGroup("/api/rooms").RequireAuthorization();
        rooms.MapPost("/", (CreateRoomRequest request, ClaimsPrincipal user, GameService games) => games.Create(request, Auth.UserId(user)));
        rooms.MapGet("/{code}", (string code, ClaimsPrincipal user, GameService games) => games.Get(code, Auth.UserId(user)));
        rooms.MapPost("/{code}/join", (string code, ClaimsPrincipal user, GameService games) => games.Join(code, Auth.UserId(user)));
        rooms.MapPost("/{code}/start", (string code, ClaimsPrincipal user, GameService games) => games.Start(code, Auth.UserId(user)));
        rooms.MapPost("/{code}/answer", (string code, AnswerRequest request, ClaimsPrincipal user, GameService games) =>
            games.Answer(code, Auth.UserId(user), request));
        rooms.MapPost("/{code}/hint", async (string code, HintRequest request, ClaimsPrincipal user, IHintService hints,
            HttpContext context, CancellationToken cancellationToken) =>
            TypedResults.Ok(await hints.Get(code, Auth.UserId(user), request, context.TraceIdentifier, cancellationToken)))
            .WithName("GetRoomHint")
            .WithSummary("Get a question-specific clue and rule out one wrong option for the current round")
            .Produces<HintResponse>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status409Conflict);
        rooms.MapGet("/hint-capabilities", (IConfiguration configuration) =>
            TypedResults.Ok(new { simulated = true, demoModes = configuration.GetValue<bool>("Hints:EnableDemoModes") }));
        rooms.MapPost("/{code}/leave", async (string code, ClaimsPrincipal user, GameService games) =>
        {
            await games.Leave(code, Auth.UserId(user));
            return Results.NoContent();
        });
        app.MapGet("/api/history", async (ClaimsPrincipal user, GameDb db) =>
        {
            var id = Auth.UserId(user);
            return await db.Players.Where(x => x.UserId == id).OrderByDescending(x => x.Room.CreatedAt).Take(50)
                .Select(x => new { x.Room.Code, x.Room.CategoryName, x.Room.Status, x.Score,
                    x.Room.CreatedAt, x.Room.FinishedAt, players = x.Room.Players.Count,
                    won = x.Room.Status == "Finished" && x.Score == x.Room.Players.Max(p => p.Score) }).ToListAsync();
        }).RequireAuthorization();
    }

    public static void MapAdmin(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole("Admin"));
        admin.MapGet("/users", async (GameDb db) => await db.Users.OrderByDescending(x => x.CreatedAt).Take(200)
            .Select(x => new { x.Id, x.Username, x.Email, x.Role, x.CreatedAt }).ToListAsync());
        admin.MapGet("/stats", async (GameDb db) => new
        {
            users = await db.Users.CountAsync(), questions = await db.Questions.CountAsync(),
            categories = await db.Categories.CountAsync(), games = await db.Rooms.CountAsync(),
            completedGames = await db.Rooms.CountAsync(x => x.Status == "Finished"),
            answers = await db.Submissions.CountAsync()
        });
        admin.MapGet("/questions", async (GameDb db) => await db.Questions.OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.CategoryId, x.Text, x.Options, x.CorrectIndex, x.Difficulty, x.Explanation, x.Hint }).ToListAsync());
        admin.MapPost("/questions", async (QuestionRequest request, GameDb db) =>
        {
            await ValidateQuestion(request, db);
            var question = new Question();
            Apply(question, request);
            db.Questions.Add(question);
            await db.SaveChangesAsync();
            return Results.Ok(new { question.Id });
        });
        admin.MapPut("/questions/{id:int}", async (int id, QuestionRequest request, GameDb db) =>
        {
            var question = await db.Questions.FindAsync(id) ?? throw new GameException("Question not found.", 404);
            await ValidateQuestion(request, db);
            Apply(question, request);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
        admin.MapDelete("/questions/{id:int}", async (int id, GameDb db) =>
        {
            var question = await db.Questions.FindAsync(id) ?? throw new GameException("Question not found.", 404);
            db.Questions.Remove(question);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
        admin.MapPost("/categories", async (CategoryRequest request, GameDb db) =>
        {
            ValidateCategory(request);
            if (await db.Categories.AnyAsync(x => x.Name.ToLower() == request.Name.Trim().ToLower()))
                throw new GameException("Category already exists.", 409);
            var category = new Category { Name = request.Name.Trim(), Description = request.Description.Trim() };
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            return Results.Ok(new { category.Id });
        });
        admin.MapPut("/categories/{id:int}", async (int id, CategoryRequest request, GameDb db) =>
        {
            ValidateCategory(request);
            var category = await db.Categories.FindAsync(id) ?? throw new GameException("Category not found.", 404);
            if (await db.Categories.AnyAsync(x => x.Id != id && x.Name.ToLower() == request.Name.Trim().ToLower()))
                throw new GameException("Category already exists.", 409);
            category.Name = request.Name.Trim();
            category.Description = request.Description.Trim();
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
        admin.MapDelete("/categories/{id:int}", async (int id, GameDb db) =>
        {
            var category = await db.Categories.FindAsync(id) ?? throw new GameException("Category not found.", 404);
            if (await db.Questions.AnyAsync(x => x.CategoryId == id))
                throw new GameException("Delete or move this category's questions first.", 409);
            db.Categories.Remove(category);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static void ValidateCategory(CategoryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 60 ||
            request.Description is null || request.Description.Length > 200)
            throw new GameException("Category needs a name (1-60 characters) and description (up to 200 characters).");
    }

    private static async Task ValidateQuestion(QuestionRequest request, GameDb db)
    {
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 500 ||
            request.Options is null || request.Options.Length != 4 ||
            request.Options.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 200) ||
            request.Options.Select(x => x.Trim().ToUpperInvariant()).Distinct().Count() != 4 ||
            request.CorrectIndex is < 0 or > 3 || request.Difficulty is not ("Easy" or "Medium" or "Hard") ||
            request.Explanation is null || request.Explanation.Length > 1000)
            throw new GameException("Provide question text, four distinct options, a correct answer, and a valid difficulty.");
        if (request.Hint is null || request.Hint.Length > 500)
            throw new GameException("A hint must be at most 500 characters.");
        if (!string.IsNullOrWhiteSpace(request.Hint) && QuestionHints.RevealsAnswer(request.Hint, request.Options[request.CorrectIndex]))
            throw new GameException("Write a clue without including the correct answer or an option letter.");
        if (!await db.Categories.AnyAsync(x => x.Id == request.CategoryId)) throw new GameException("Select an existing category.");
    }

    private static void Apply(Question q, QuestionRequest request)
    {
        q.CategoryId = request.CategoryId; q.Text = request.Text.Trim(); q.Options = request.Options.Select(x => x.Trim()).ToArray();
        q.CorrectIndex = request.CorrectIndex; q.Difficulty = request.Difficulty; q.Explanation = request.Explanation.Trim();
        q.Hint = request.Hint.Trim();
    }
}
