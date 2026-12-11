using GameVerse.Api;

namespace GameVerse.Tests;

public class ScoringTests
{
    [Theory]
    [InlineData(true, 0, 20, 1000)]
    [InlineData(true, 10, 20, 750)]
    [InlineData(true, 19.99, 20, 500)]
    [InlineData(false, 1, 20, 0)]
    [InlineData(true, 20, 20, 0)]
    [InlineData(true, 21, 20, 0)]
    public void Scores_use_server_time_and_reject_expired_answers(bool correct, double elapsed, int limit, int expected)
        => Assert.Equal(expected, GameRules.Score(correct, elapsed, limit));
}
