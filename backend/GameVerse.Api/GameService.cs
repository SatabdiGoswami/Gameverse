using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Prometheus;

namespace GameVerse.Api;

// One authoritative writer per API instance. Deploy one replica until a distributed coordinator exists.
public sealed class GameService(IDbContextFactory<GameDb> factory, IHubContext<GameHub> hub, TimeProvider clock)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private static readonly Counter Completed = Metrics.CreateCounter("gameverse_games_completed_total", "Completed games on this process.");

    private static List<QuestionSnapshot> Questions(GameRoom room)
        => JsonSerializer.Deserialize<List<QuestionSnapshot>>(room.QuestionsJson)
           ?? throw new InvalidOperationException("Stored questions are invalid.");

    private static IQueryable<GameRoom> Loaded(GameDb db) => db.Rooms
        .Include(x => x.Players).ThenInclude(x => x.User).Include(x => x.Submissions).AsSplitQuery();

    private static async Task<GameRoom> Find(GameDb db, string code)
        => await Loaded(db).SingleOrDefaultAsync(x => x.Code == code.ToUpperInvariant())
           ?? throw new GameException("Room not found. Check the six-character code.", 404);

    private static void RequireMember(GameRoom room, Guid userId)
    {
        if (room.Players.All(x => x.UserId != userId))
            throw new GameException("Join this room before accessing it.", 403);
    }

    public async Task<RoomView> Get(string code, Guid userId)
    {
        await gate.WaitAsync();
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            var room = await Find(db, code);
            RequireMember(room, userId);
            return View(room, userId);
        }
        finally { gate.Release(); }
    }

    public async Task<HintState> ReadHintState(string code, Guid userId, int round, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            var room = await Loaded(db).AsNoTracking().SingleOrDefaultAsync(x => x.Code == code.ToUpperInvariant(), cancellationToken)
                ?? throw new GameException("Room not found. Check the six-character code.", 404);
            RequireMember(room, userId);
            if (room.Status != "Question" || room.CurrentRound != round || clock.GetUtcNow() >= room.Deadline)
                throw new GameException("Hints are only available during the current question.", 409);
            if (room.Submissions.Any(x => x.UserId == userId && x.Round == round))
                throw new GameException("Your answer is locked; hints are no longer available.", 409);
            var question = Questions(room)[round];
            var hint = QuestionHints.Find(question);
            if (hint is null || QuestionHints.RevealsAnswer(hint, question.Options[question.CorrectIndex]))
                throw new GameException("A clue is not available for this question. Ask an administrator to add a hint for future games.", 409);
            // Stable for every member and repeat request: never eliminate additional choices.
            return new HintState(round, Enumerable.Range(0, 4).First(x => x != question.CorrectIndex), hint);
        }
        finally { gate.Release(); }
    }

    public async Task<RoomView> Create(CreateRoomRequest request, Guid userId)
    {
        if (request.QuestionCount is not (3 or 5 or 10) || request.SecondsPerQuestion is not (15 or 20))
            throw new GameException("Choose 3, 5 or 10 questions and a 15 or 20 second timer.");
        if (request.Difficulty is not (null or "Easy" or "Medium" or "Hard"))
            throw new GameException("Unknown difficulty.");
        await gate.WaitAsync();
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            if (await db.Players.CountAsync(x => x.UserId == userId && x.Room.Status == "Lobby") >= 3)
                throw new GameException("You already have three open lobbies. Leave one before creating another.", 409);
            var category = request.CategoryId is null ? null : await db.Categories.FindAsync(request.CategoryId);
            if (request.CategoryId is not null && category is null)
                throw new GameException("Category not found.", 404);
            var pool = await db.Questions.Where(x =>
                (request.CategoryId == null || x.CategoryId == request.CategoryId) &&
                (request.Difficulty == null || x.Difficulty == request.Difficulty)).ToListAsync();
            if (pool.Count < request.QuestionCount)
                throw new GameException($"Only {pool.Count} questions match. Choose fewer rounds or a different category/difficulty.");
            RandomNumberGenerator.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pool));
            string code;
            do { code = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 6); }
            while (await db.Rooms.AnyAsync(x => x.Code == code));
            var room = new GameRoom
            {
                Code = code, HostId = userId, CategoryName = category?.Name ?? "Mixed universe",
                SecondsPerQuestion = request.SecondsPerQuestion, CreatedAt = clock.GetUtcNow(),
                QuestionsJson = JsonSerializer.Serialize(pool.Take(request.QuestionCount)
                    .Select(x => new QuestionSnapshot(x.Id, x.Text, x.Options, x.CorrectIndex, x.Difficulty, x.Explanation, x.Hint))
                    .Select(x => x with { Hint = QuestionHints.Find(x) ?? "" })),
                Players = [new RoomPlayer { UserId = userId }]
            };
            db.Rooms.Add(room);
            await db.SaveChangesAsync();
            return View(await Find(db, code), userId);
        }
        finally { gate.Release(); }
    }

    public Task<RoomView> Join(string code, Guid userId) => Change(code, userId, (room, _) =>
    {
        if (room.Players.Any(x => x.UserId == userId)) return;
        if (room.Status != "Lobby") throw new GameException("This game has already started.", 409);
        if (room.Players.Count >= 12) throw new GameException("This room is full (12 players).", 409);
        room.Players.Add(new RoomPlayer { UserId = userId });
    }, requireMember: false);

    public Task<RoomView> Start(string code, Guid userId) => Change(code, userId, (room, _) =>
    {
        if (room.HostId != userId) throw new GameException("Only the host can start the game.", 403);
        if (room.Status != "Lobby") throw new GameException("The game has already started.", 409);
        room.Status = "Question";
        room.StartedAt = clock.GetUtcNow();
        room.Deadline = room.StartedAt.Value.AddSeconds(room.SecondsPerQuestion);
    });

    public Task<RoomView> Answer(string code, Guid userId, AnswerRequest request) => Change(code, userId, (room, _) =>
    {
        var now = clock.GetUtcNow();
        if (room.Status != "Question" || request.Round != room.CurrentRound || now >= room.Deadline)
            throw new GameException("This question is closed.", 409);
        if (request.OptionIndex is < 0 or > 3) throw new GameException("Choose one of the four answers.");
        if (room.Submissions.Any(x => x.UserId == userId && x.Round == request.Round))
            throw new GameException("Your answer has already been locked in.", 409);
        var question = Questions(room)[room.CurrentRound];
        var elapsed = (now - room.Deadline!.Value.AddSeconds(-room.SecondsPerQuestion)).TotalSeconds;
        room.Submissions.Add(new Submission
        {
            UserId = userId, Round = request.Round, OptionIndex = request.OptionIndex, AnsweredAt = now,
            Points = GameRules.Score(request.OptionIndex == question.CorrectIndex, elapsed, room.SecondsPerQuestion)
        });
    });

    public async Task Leave(string code, Guid userId)
    {
        await gate.WaitAsync();
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            var room = await Find(db, code);
            RequireMember(room, userId);
            if (room.Status != "Lobby") throw new GameException("You can only leave a waiting lobby. Active games keep your score.", 409);
            db.Players.Remove(room.Players.Single(x => x.UserId == userId));
            room.Players.RemoveAll(x => x.UserId == userId);
            if (room.Players.Count == 0) db.Rooms.Remove(room);
            else if (room.HostId == userId) room.HostId = room.Players[0].UserId;
            await db.SaveChangesAsync();
        }
        finally { gate.Release(); }
        await Notify(code.ToUpperInvariant());
    }

    private async Task<RoomView> Change(string code, Guid userId, Action<GameRoom, GameDb> action, bool requireMember = true)
    {
        RoomView result;
        await gate.WaitAsync();
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            var room = await Find(db, code);
            if (requireMember) RequireMember(room, userId);
            action(room, db);
            await db.SaveChangesAsync();
            // Populate newly joined users before projecting the response.
            foreach (var player in room.Players.Where(x => x.User is null))
                await db.Entry(player).Reference(x => x.User).LoadAsync();
            result = View(room, userId);
        }
        finally { gate.Release(); }
        await Notify(result.Code);
        return result;
    }

    public async Task Tick()
    {
        var changed = new List<string>();
        await gate.WaitAsync();
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            var now = clock.GetUtcNow();
            var rooms = await Loaded(db).Where(x =>
                (x.Status == "Question" || x.Status == "Reveal") && x.Deadline <= now).ToListAsync();
            foreach (var room in rooms)
            {
                if (room.Status == "Question")
                {
                    foreach (var answer in room.Submissions.Where(x => x.Round == room.CurrentRound))
                        room.Players.Single(x => x.UserId == answer.UserId).Score += answer.Points;
                    room.Status = "Reveal";
                    room.Deadline = now.AddSeconds(4);
                }
                else if (room.CurrentRound + 1 >= Questions(room).Count)
                {
                    room.Status = "Finished";
                    room.FinishedAt = now;
                    room.Deadline = null;
                }
                else
                {
                    room.CurrentRound++;
                    room.Status = "Question";
                    room.Deadline = now.AddSeconds(room.SecondsPerQuestion);
                }
                changed.Add(room.Code);
            }
            await db.SaveChangesAsync();
            Completed.Inc(rooms.Count(x => x.Status == "Finished"));
        }
        finally { gate.Release(); }
        foreach (var code in changed) await Notify(code);
    }

    private Task Notify(string code) => hub.Clients.Group(code).SendAsync("RoomUpdated");

    private RoomView View(GameRoom room, Guid userId)
    {
        var questions = Questions(room);
        var showQuestion = room.Status is "Question" or "Reveal";
        var q = questions[room.CurrentRound];
        return new RoomView(room.Code, room.HostId, room.Status, room.CategoryName, room.CurrentRound, questions.Count,
            room.SecondsPerQuestion, room.Deadline, clock.GetUtcNow(),
            showQuestion ? new QuestionView(q.Text, q.Options, q.Difficulty,
                room.Status == "Reveal" ? q.CorrectIndex : null, room.Status == "Reveal" ? q.Explanation : null) : null,
            room.Submissions.SingleOrDefault(x => x.UserId == userId && x.Round == room.CurrentRound)?.OptionIndex,
            room.Players.OrderByDescending(x => x.Score).ThenBy(x => x.User.Username)
                .Select(x => new PlayerView(x.UserId, x.User.Username, x.Score,
                    room.Submissions.Any(a => a.UserId == x.UserId && a.Round == room.CurrentRound))).ToList());
    }
}

[Authorize]
public class GameHub(GameService games) : Hub
{
    public async Task WatchRoom(string code)
    {
        try
        {
            await games.Get(code, Guid.Parse(Context.User!.FindFirstValue(ClaimTypes.NameIdentifier)!));
            await Groups.AddToGroupAsync(Context.ConnectionId, code.ToUpperInvariant());
        }
        catch (GameException ex) { throw new HubException(ex.Message); }
    }
}

public sealed class GameTicker(GameService games, ILogger<GameTicker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try { await games.Tick(); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Game tick failed; persisted deadlines will be retried.");
                    await Task.Delay(1000, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
