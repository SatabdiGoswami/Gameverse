using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using GameVerse.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace GameVerse.Tests;

public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TEST_DATABASE")))
            Skip = "Set TEST_DATABASE to a PostgreSQL connection with CREATE DATABASE permission.";
    }
}

public sealed class TestClock : TimeProvider
{
    // Align with database timestamp precision so a frozen clock truly has zero elapsed time.
    private DateTimeOffset now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(int seconds) => now = now.AddSeconds(seconds);
}

public sealed class TestServer(string connection, TestClock clock, bool demoHints = true) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:GameVerse"] = connection,
            ["Jwt:Key"] = "integration-test-only-signing-key-not-for-deployment",
            ["Hints:EnableDemoModes"] = demoHints.ToString(),
            ["Logging:LogLevel:Default"] = "Warning"
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
            services.RemoveAll<IHostedService>();
        });
    }
}

public class MultiplayerTests
{
    [DatabaseFact]
    public async Task Hints_use_stored_state_are_equal_for_players_and_never_mutate_the_game()
    {
        await WithDatabase(async connection =>
        {
            var clock = new TestClock();
            await using var server = new TestServer(connection, clock);
            await Initialize(server);
            using var host = await Register(server, "HintHost");
            using var rival = await Register(server, "HintRival");
            using var outsider = await Register(server, "HintOutsider");
            var created = await host.PostAsJsonAsync("/api/rooms/", new CreateRoomRequest(null, 3, 20));
            created.EnsureSuccessStatusCode();
            var room = (await created.Content.ReadFromJsonAsync<RoomView>())!;
            var path = $"/api/rooms/{room.Code}";
            (await rival.PostAsync(path + "/join", null)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsJsonAsync(path + "/hint", new { round = 0 })).StatusCode);
            (await host.PostAsync(path + "/start", null)).EnsureSuccessStatusCode();
            var before = await StoredState(server);
            var snapshots = JsonSerializer.Deserialize<List<QuestionSnapshot>>((await ReadStoredRoom(server, room.Code)).QuestionsJson)!;
            string? text = null;
            foreach (var mode in new[] { "success", "validation", "timeout" })
            {
                foreach (var client in new[] { host, rival })
                {
                    var response = await client.PostAsJsonAsync(path + "/hint", new { round = 0, mode });
                    response.EnsureSuccessStatusCode();
                    var hint = await response.Content.ReadFromJsonAsync<JsonElement>();
                    Assert.Equal(0, hint.GetProperty("round").GetInt32());
                    var excluded = hint.GetProperty("excludedOption").GetInt32();
                    Assert.InRange(excluded, 0, 3);
                    Assert.NotEqual(snapshots[0].CorrectIndex, excluded);
                    Assert.Equal(mode != "success", hint.GetProperty("fallback").GetBoolean());
                    Assert.Equal(response.Headers.GetValues("X-Request-Id").Single(), hint.GetProperty("requestId").GetString());
                    text ??= hint.GetProperty("text").GetString();
                    Assert.Equal(text, hint.GetProperty("text").GetString());
                    Assert.Equal(snapshots[0].Hint, text);
                    Assert.False(QuestionHints.RevealsAnswer(text!, snapshots[0].Options[snapshots[0].CorrectIndex]));
                    Assert.Equal(before, await StoredState(server));
                }
            }
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(path + "/hint", new { round = 0 })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await host.PostAsJsonAsync(path + "/hint", new { round = 0, mode = "unknown" })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsJsonAsync(path + "/hint", new { round = 1 })).StatusCode);
            (await host.PostAsJsonAsync(path + "/answer", new AnswerRequest(0, 0))).EnsureSuccessStatusCode();
            var locked = await StoredState(server);
            Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsJsonAsync(path + "/hint", new { round = 0 })).StatusCode);
            clock.Advance(20);
            Assert.Equal(HttpStatusCode.Conflict, (await rival.PostAsJsonAsync(path + "/hint", new { round = 0 })).StatusCode);
            Assert.Equal(locked, await StoredState(server));
        });
    }

    [DatabaseFact]
    public async Task Demo_hints_are_specific_and_work_for_snapshots_created_before_hints_existed()
    {
        await WithDatabase(async connection =>
        {
            await using var server = new TestServer(connection, new TestClock());
            await Initialize(server);
            using var host = await Register(server, "LegacyHints");
            await using var db = await server.Services.GetRequiredService<IDbContextFactory<GameDb>>().CreateDbContextAsync();
            var questions = await db.Questions.ToListAsync();
            Assert.Equal(24, questions.Select(x => x.Hint).Distinct().Count());
            foreach (var q in questions)
            {
                var legacy = new QuestionSnapshot(q.Id, q.Text, q.Options, q.CorrectIndex, q.Difficulty, q.Explanation);
                Assert.False(string.IsNullOrWhiteSpace(q.Hint));
                Assert.NotEqual(q.Explanation, q.Hint);
                Assert.DoesNotContain("Rule out option", q.Hint);
                Assert.False(QuestionHints.RevealsAnswer(q.Hint, q.Options[q.CorrectIndex]));
                Assert.Equal(q.Hint, QuestionHints.Find(legacy));
                Assert.Null(QuestionHints.Find(legacy with { Text = "A different question?" }));
                Assert.Null(QuestionHints.Find(legacy with { Options = ["Changed", .. q.Options.Skip(1)] }));
            }
            var created = await host.PostAsJsonAsync("/api/rooms/", new CreateRoomRequest(null, 3, 20));
            created.EnsureSuccessStatusCode();
            var room = (await created.Content.ReadFromJsonAsync<RoomView>())!;
            var stored = await db.Rooms.SingleAsync(x => x.Code == room.Code);
            var snapshots = JsonSerializer.Deserialize<List<QuestionSnapshot>>(stored.QuestionsJson)!;
            stored.QuestionsJson = JsonSerializer.Serialize(snapshots.Select(x => new
            {
                x.Id, x.Text, x.Options, x.CorrectIndex, x.Difficulty, x.Explanation
            }));
            await db.SaveChangesAsync();
            var path = $"/api/rooms/{room.Code}";
            (await host.PostAsync(path + "/start", null)).EnsureSuccessStatusCode();
            var response = await host.PostAsJsonAsync(path + "/hint", new { round = 0 });
            response.EnsureSuccessStatusCode();
            Assert.Equal(snapshots[0].Hint, (await response.Content.ReadFromJsonAsync<HintResponse>())!.Text);
        });
    }

    [DatabaseFact]
    public async Task Authored_hints_are_snapshotted_and_missing_clues_are_reported_without_revealing_answers()
    {
        await WithDatabase(async connection =>
        {
            await using var server = new TestServer(connection, new TestClock());
            await Initialize(server);
            using var host = await Register(server, "CustomHints");
            const string clue = "Think about the underlying concept before choosing.";
            await using var db = await server.Services.GetRequiredService<IDbContextFactory<GameDb>>().CreateDbContextAsync();
            await db.Questions.ExecuteUpdateAsync(s => s.SetProperty(x => x.Hint, clue));
            var created = await host.PostAsJsonAsync("/api/rooms/", new CreateRoomRequest(null, 3, 20));
            created.EnsureSuccessStatusCode();
            var room = (await created.Content.ReadFromJsonAsync<RoomView>())!;
            await db.Questions.ExecuteUpdateAsync(s => s.SetProperty(x => x.Hint, "An edited clue for future rooms."));
            var path = $"/api/rooms/{room.Code}";
            var started = await host.PostAsync(path + "/start", null);
            started.EnsureSuccessStatusCode();
            var question = (await started.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("question");
            Assert.False(question.TryGetProperty("hint", out _));
            Assert.Equal(JsonValueKind.Null, question.GetProperty("correctIndex").ValueKind);
            Assert.Equal(JsonValueKind.Null, question.GetProperty("explanation").ValueKind);
            var response = await host.PostAsJsonAsync(path + "/hint", new { round = 0 });
            response.EnsureSuccessStatusCode();
            Assert.Equal(clue, (await response.Content.ReadFromJsonAsync<HintResponse>())!.Text);

            var stored = await db.Rooms.SingleAsync(x => x.Code == room.Code);
            var snapshots = JsonSerializer.Deserialize<List<QuestionSnapshot>>(stored.QuestionsJson)!;
            snapshots[0] = snapshots[0] with { Text = "Custom question without an authored clue?", Hint = "" };
            stored.QuestionsJson = JsonSerializer.Serialize(snapshots);
            await db.SaveChangesAsync();
            var unavailable = await host.PostAsJsonAsync(path + "/hint", new { round = 0 });
            Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);
            Assert.Contains("A clue is not available", await unavailable.Content.ReadAsStringAsync());

            snapshots[0] = snapshots[0] with { Hint = $"The answer is {snapshots[0].Options[snapshots[0].CorrectIndex]}." };
            stored.QuestionsJson = JsonSerializer.Serialize(snapshots);
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsJsonAsync(path + "/hint", new { round = 0 })).StatusCode);
        });
    }

    [DatabaseFact]
    public async Task Hint_fault_simulation_is_disabled_unless_explicitly_enabled()
    {
        await WithDatabase(async connection =>
        {
            await using var server = new TestServer(connection, new TestClock(), demoHints: false);
            await Initialize(server);
            using var host = await Register(server, "ProductionHost");
            var created = await host.PostAsJsonAsync("/api/rooms/", new CreateRoomRequest(null, 3, 20));
            created.EnsureSuccessStatusCode();
            var room = (await created.Content.ReadFromJsonAsync<RoomView>())!;
            var path = $"/api/rooms/{room.Code}";
            (await host.PostAsync(path + "/start", null)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Forbidden, (await host.PostAsJsonAsync(path + "/hint", new { round = 0, mode = "timeout" })).StatusCode);
            (await host.PostAsJsonAsync(path + "/hint", new { round = 0 })).EnsureSuccessStatusCode();
        });
    }

    [DatabaseFact]
    public async Task Rejected_answers_preserve_database_state_and_return_a_traceable_request_id()
    {
        await WithDatabase(async connection =>
        {
            var clock = new TestClock();
            await using var server = new TestServer(connection, clock);
            await Initialize(server);
            using var host = await Register(server, "RejectionHost");
            var created = await host.PostAsJsonAsync("/api/rooms/", new CreateRoomRequest(null, 3, 20));
            created.EnsureSuccessStatusCode();
            var room = (await created.Content.ReadFromJsonAsync<RoomView>())!;
            var path = $"/api/rooms/{room.Code}";
            (await host.PostAsync(path + "/start", null)).EnsureSuccessStatusCode();
            async Task Reject(AnswerRequest request, HttpStatusCode status)
            {
                var before = await StoredState(server);
                var response = await host.PostAsJsonAsync(path + "/answer", request);
                Assert.Equal(status, response.StatusCode);
                var error = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(response.Headers.GetValues("X-Request-Id").Single(), error.GetProperty("requestId").GetString());
                Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("detail").GetString()));
                Assert.Equal(before, await StoredState(server));
            }
            await Reject(new AnswerRequest(0, 4), HttpStatusCode.BadRequest);
            (await host.PostAsJsonAsync(path + "/answer", new AnswerRequest(0, 0))).EnsureSuccessStatusCode();
            await Reject(new AnswerRequest(0, 1), HttpStatusCode.Conflict);
            clock.Advance(20);
            await Reject(new AnswerRequest(0, 2), HttpStatusCode.Conflict);
        });
    }

    private static async Task<string> StoredState(TestServer server)
    {
        await using var db = await server.Services.GetRequiredService<IDbContextFactory<GameDb>>().CreateDbContextAsync();
        return JsonSerializer.Serialize(new
        {
            rooms = await db.Rooms.AsNoTracking().OrderBy(x => x.Id).ToListAsync(),
            players = await db.Players.AsNoTracking().OrderBy(x => x.UserId).Select(x => new { x.RoomId, x.UserId, x.Score }).ToListAsync(),
            answers = await db.Submissions.AsNoTracking().OrderBy(x => x.UserId).ThenBy(x => x.Round).ToListAsync()
        });
    }

    private static async Task<HttpClient> Register(TestServer server, string name)
    {
        var client = server.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new { username = name, email = $"{name}@example.test", password = "test-password-1234" });
        response.EnsureSuccessStatusCode();
        var session = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        return client;
    }

    [DatabaseFact]
    public async Task Multiplayer_enforces_authority_deadlines_and_persists_across_server_restart()
    {
        await WithDatabase(async connection =>
        {
            var clock = new TestClock();
            var server = new TestServer(connection, clock);
            try
            {
                await Initialize(server);
                using var host = await Register(server, "Host");
                using var rival = await Register(server, "Rival");
                using var outsider = await Register(server, "Outsider");
                using var anonymous = server.CreateClient();
                Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/history")).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await rival.GetAsync("/api/admin/questions")).StatusCode);
                var created = await host.PostAsJsonAsync("/api/rooms/", new CreateRoomRequest(null, 3, 15));
                created.EnsureSuccessStatusCode();
                var room = (await created.Content.ReadFromJsonAsync<RoomView>())!;
                var path = $"/api/rooms/{room.Code}";
                Assert.Null(room.Question);
                Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(path)).StatusCode);
                (await rival.PostAsync(path + "/join", null)).EnsureSuccessStatusCode();
                Assert.Equal(HttpStatusCode.Forbidden, (await rival.PostAsync(path + "/start", null)).StatusCode);
                (await host.PostAsync(path + "/start", null)).EnsureSuccessStatusCode();
                room = (await host.GetFromJsonAsync<RoomView>(path))!;
                Assert.Equal(2, room.Players.Count);
                Assert.Null(room.Question!.CorrectIndex);
                Assert.Null(room.Question.Explanation);
                Assert.Equal(HttpStatusCode.Conflict, (await outsider.PostAsync(path + "/join", null)).StatusCode);
                var savedRoom = await ReadStoredRoom(server, room.Code);
                var snapshots = JsonSerializer.Deserialize<List<QuestionSnapshot>>(savedRoom.QuestionsJson)!;
                var correct = snapshots[0].CorrectIndex;
                var submissions = await Task.WhenAll(
                    host.PostAsJsonAsync(path + "/answer", new AnswerRequest(0, correct)),
                    host.PostAsJsonAsync(path + "/answer", new AnswerRequest(0, correct)));
                Assert.Single(submissions, x => x.StatusCode == HttpStatusCode.OK);
                Assert.Single(submissions, x => x.StatusCode == HttpStatusCode.Conflict);
                Assert.All((await rival.GetFromJsonAsync<RoomView>(path))!.Players, x => Assert.Equal(0, x.Score));
                clock.Advance(15);
                Assert.Equal(HttpStatusCode.Conflict, (await rival.PostAsJsonAsync(path + "/answer", new AnswerRequest(0, correct))).StatusCode);
                await server.Services.GetRequiredService<GameService>().Tick();
                room = (await host.GetFromJsonAsync<RoomView>(path))!;
                Assert.Equal("Reveal", room.Status);
                Assert.Equal(correct, room.Question!.CorrectIndex);
                Assert.Equal(1000, room.Players.Single(x => x.Username == "Host").Score);

                // Recreate the entire host against the same database, retaining token and clock.
                var bearer = host.DefaultRequestHeaders.Authorization;
                await server.DisposeAsync();
                server = new TestServer(connection, clock);
                using var reconnected = server.CreateClient();
                reconnected.DefaultRequestHeaders.Authorization = bearer;
                room = (await reconnected.GetFromJsonAsync<RoomView>(path))!;
                Assert.Equal("Reveal", room.Status);
                Assert.Equal(1000, room.Players.Single(x => x.Username == "Host").Score);
                Assert.Equal(correct, room.SelectedOption);
                clock.Advance(4);
                await server.Services.GetRequiredService<GameService>().Tick();
                Assert.Equal(HttpStatusCode.Conflict, (await reconnected.PostAsJsonAsync(path + "/answer", new AnswerRequest(0, correct))).StatusCode);
                for (var round = 1; round < 3; round++)
                {
                    (await reconnected.PostAsJsonAsync(path + "/answer", new AnswerRequest(round, snapshots[round].CorrectIndex))).EnsureSuccessStatusCode();
                    clock.Advance(15);
                    await server.Services.GetRequiredService<GameService>().Tick();
                    clock.Advance(4);
                    await server.Services.GetRequiredService<GameService>().Tick();
                }
                room = (await reconnected.GetFromJsonAsync<RoomView>(path))!;
                Assert.Equal("Finished", room.Status);
                Assert.Equal(3000, room.Players[0].Score);
                var history = await reconnected.GetFromJsonAsync<JsonElement>("/api/history");
                Assert.True(history[0].GetProperty("won").GetBoolean());
                Assert.Equal(3000, history[0].GetProperty("score").GetInt32());
                var leaders = await reconnected.GetFromJsonAsync<JsonElement>("/api/leaderboard?period=week");
                Assert.Equal("Host", leaders[0].GetProperty("username").GetString());
                Assert.Equal(1, leaders[0].GetProperty("wins").GetInt32());
            }
            finally { await server.DisposeAsync(); }
        });
    }

    [DatabaseFact]
    public async Task Admin_crud_validates_content_and_preserves_room_snapshots()
    {
        await WithDatabase(async connection =>
        {
            var clock = new TestClock();
            await using var server = new TestServer(connection, clock);
            await Initialize(server);
            using var registered = await Register(server, "Admin");
            await using (var db = await server.Services.GetRequiredService<IDbContextFactory<GameDb>>().CreateDbContextAsync())
            {
                var user = await db.Users.SingleAsync();
                user.Role = "Admin";
                await db.SaveChangesAsync();
            }
            using var admin = server.CreateClient();
            var login = await admin.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin@example.test", "test-password-1234"));
            login.EnsureSuccessStatusCode();
            var auth = await login.Content.ReadFromJsonAsync<JsonElement>();
            admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("token").GetString());
            var categoryResult = await admin.PostAsJsonAsync("/api/admin/categories", new CategoryRequest("Test category", "Temporary test"));
            categoryResult.EnsureSuccessStatusCode();
            var categoryId = (await categoryResult.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var invalid = new QuestionRequest(categoryId, "Invalid?", ["A", "A", "C", "D"], 0, "Easy", "");
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admin/questions", invalid)).StatusCode);
            var question = invalid with { Text = "Which number is even?", Options = ["1", "2", "3", "5"], CorrectIndex = 1, Hint = "Look for a number that can be split into equal pairs." };
            foreach (var hint in new[] { "The answer is 2.", "Choose option B.", new string('x', 501) })
                Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admin/questions", question with { Hint = hint })).StatusCode);
            var response = await admin.PostAsJsonAsync("/api/admin/questions", question);
            response.EnsureSuccessStatusCode();
            var questionId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            var bank = await admin.GetFromJsonAsync<JsonElement>("/api/admin/questions");
            Assert.Equal(question.Hint, bank.EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == questionId).GetProperty("hint").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/admin/categories/{categoryId}")).StatusCode);
            (await admin.PutAsJsonAsync($"/api/admin/questions/{questionId}", question with { Explanation = "Two is divisible by two." })).EnsureSuccessStatusCode();
            var created = await admin.PostAsJsonAsync("/api/rooms/", new CreateRoomRequest(null, 3, 15));
            created.EnsureSuccessStatusCode();
            var room = (await created.Content.ReadFromJsonAsync<RoomView>())!;
            var before = (await ReadStoredRoom(server, room.Code)).QuestionsJson;
            (await admin.DeleteAsync($"/api/admin/questions/{questionId}")).EnsureSuccessStatusCode();
            (await admin.DeleteAsync($"/api/admin/categories/{categoryId}")).EnsureSuccessStatusCode();
            Assert.Equal(before, (await ReadStoredRoom(server, room.Code)).QuestionsJson);
            (await admin.GetAsync("/api/admin/users")).EnsureSuccessStatusCode();
            (await admin.GetAsync("/api/admin/stats")).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/rooms/", new CreateRoomRequest(null, 2, 20))).StatusCode);
        });
    }

    private static async Task Initialize(TestServer server)
    {
        await using var db = await server.Services.GetRequiredService<IDbContextFactory<GameDb>>().CreateDbContextAsync();
        Assert.StartsWith("gameverse_test_", db.Database.GetDbConnection().Database);
        await db.Database.MigrateAsync();
        await DemoQuestions.Seed(db);
    }

    private static async Task<GameRoom> ReadStoredRoom(TestServer server, string code)
    {
        await using var db = await server.Services.GetRequiredService<IDbContextFactory<GameDb>>().CreateDbContextAsync();
        return await db.Rooms.AsNoTracking().SingleAsync(x => x.Code == code);
    }

    private static async Task WithDatabase(Func<string, Task> test)
    {
        var name = $"gameverse_test_{Guid.NewGuid():N}";
        var config = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TEST_DATABASE")!) { Database = "postgres", Pooling = false };
        await using var control = new NpgsqlConnection(config.ConnectionString);
        await control.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", control)) await create.ExecuteNonQueryAsync();
        try
        {
            config.Database = name;
            await test(config.ConnectionString);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{name}\" WITH (FORCE)", control);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
