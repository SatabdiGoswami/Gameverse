using Microsoft.EntityFrameworkCore;

namespace GameVerse.Api;

public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Username { get; set; } = "";
    public string NormalizedUsername { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "Player";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

public class Question
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public string Text { get; set; } = "";
    public string[] Options { get; set; } = [];
    public int CorrectIndex { get; set; }
    public string Difficulty { get; set; } = "Easy";
    public string Explanation { get; set; } = "";
    public string Hint { get; set; } = "";
}

public class GameRoom
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public Guid HostId { get; set; }
    public string Status { get; set; } = "Lobby";
    public int SecondsPerQuestion { get; set; } = 20;
    public int CurrentRound { get; set; }
    public string QuestionsJson { get; set; } = "[]";
    public string CategoryName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset? Deadline { get; set; }
    public List<RoomPlayer> Players { get; set; } = [];
    public List<Submission> Submissions { get; set; } = [];
}

public class RoomPlayer
{
    public Guid RoomId { get; set; }
    public GameRoom Room { get; set; } = null!;
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public int Score { get; set; }
}

public class Submission
{
    public Guid RoomId { get; set; }
    public GameRoom Room { get; set; } = null!;
    public Guid UserId { get; set; }
    public int Round { get; set; }
    public int OptionIndex { get; set; }
    public int Points { get; set; }
    public DateTimeOffset AnsweredAt { get; set; }
}

public class GameDb(DbContextOptions<GameDb> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<GameRoom> Rooms => Set<GameRoom>();
    public DbSet<RoomPlayer> Players => Set<RoomPlayer>();
    public DbSet<Submission> Submissions => Set<Submission>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<AppUser>().HasIndex(x => x.Email).IsUnique();
        model.Entity<AppUser>().HasIndex(x => x.NormalizedUsername).IsUnique();
        model.Entity<Category>().HasIndex(x => x.Name).IsUnique();
        model.Entity<GameRoom>().HasIndex(x => x.Code).IsUnique();
        model.Entity<GameRoom>().HasIndex(x => new { x.Status, x.Deadline });
        model.Entity<GameRoom>().Property(x => x.QuestionsJson).HasColumnType("jsonb");
        model.Entity<GameRoom>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.HostId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<RoomPlayer>().HasKey(x => new { x.RoomId, x.UserId });
        model.Entity<Submission>().HasKey(x => new { x.RoomId, x.UserId, x.Round });
        model.Entity<Submission>().HasOne<RoomPlayer>().WithMany()
            .HasForeignKey(x => new { x.RoomId, x.UserId }).OnDelete(DeleteBehavior.Cascade);
        model.Entity<Question>().HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public record RegisterRequest(string Username, string Email, string Password);
public record LoginRequest(string Email, string Password);
public record CreateRoomRequest(int? CategoryId, int QuestionCount = 5, int SecondsPerQuestion = 20, string? Difficulty = null);
public record AnswerRequest(int Round, int OptionIndex);
public record CategoryRequest(string Name, string Description);
public record QuestionRequest(int CategoryId, string Text, string[] Options, int CorrectIndex, string Difficulty, string Explanation, string Hint = "");
public record QuestionSnapshot(int Id, string Text, string[] Options, int CorrectIndex, string Difficulty, string Explanation, string Hint = "");
public record PlayerView(Guid UserId, string Username, int Score, bool HasAnswered);
public record QuestionView(string Text, string[] Options, string Difficulty, int? CorrectIndex, string? Explanation);
public record RoomView(string Code, Guid HostId, string Status, string CategoryName, int Round, int TotalRounds,
    int SecondsPerQuestion, DateTimeOffset? Deadline, DateTimeOffset ServerTime, QuestionView? Question,
    int? SelectedOption, List<PlayerView> Players);

public class GameException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

public static class GameRules
{
    public static int Score(bool correct, double elapsedSeconds, int limitSeconds)
    {
        if (limitSeconds <= 0 || elapsedSeconds < 0 || !double.IsFinite(elapsedSeconds))
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        return !correct || elapsedSeconds >= limitSeconds
            ? 0 : 500 + (int)(500 * (1 - elapsedSeconds / limitSeconds));
    }
}
