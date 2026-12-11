using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GameVerse.Api;

public class DesignFactory : IDesignTimeDbContextFactory<GameDb>
{
    public GameDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<GameDb>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__GameVerse")
            ?? throw new InvalidOperationException("Set ConnectionStrings__GameVerse before using dotnet ef.")).Options);
}
