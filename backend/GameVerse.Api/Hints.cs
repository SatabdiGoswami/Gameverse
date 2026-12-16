using System.Text.RegularExpressions;

namespace GameVerse.Api;

/// <summary>Requests a hint for the current round; fault modes require explicit server opt-in.</summary>
public sealed record HintRequest(int Round, string Mode = "success");

/// <summary>A simulated, read-only hint derived from the room's stored question snapshot.</summary>
public sealed record HintResponse(int Round, int ExcludedOption, string Text, bool Fallback, string Mode, string RequestId);

public sealed record HintState(int Round, int ExcludedOption, string Text);

public static class QuestionHints
{
    public static string? Find(QuestionSnapshot question) =>
        string.IsNullOrWhiteSpace(question.Hint) ? DemoQuestions.FindHint(question) : question.Hint.Trim();

    public static bool RevealsAnswer(string hint, string answer) =>
        Regex.IsMatch(hint, $@"(?<!\w){Regex.Escape(answer.Trim())}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
        Regex.IsMatch(hint, @"\b(?:option|answer|choice)\s+[A-D]\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}

public interface IHintService
{
    Task<HintResponse> Get(string code, Guid userId, HintRequest request, string requestId, CancellationToken cancellationToken);
}

public sealed class HintService(GameService games, IConfiguration configuration, ILogger<HintService> logger) : IHintService
{
    public async Task<HintResponse> Get(string code, Guid userId, HintRequest request, string requestId, CancellationToken cancellationToken)
    {
        if (request.Mode is not ("success" or "validation" or "timeout"))
            throw new GameException("Choose a supported hint mode.");
        if (request.Mode != "success" && !configuration.GetValue<bool>("Hints:EnableDemoModes"))
            throw new GameException("Hint fault simulation is disabled on this server.", 403);

        var state = await games.ReadHintState(code, userId, request.Round, cancellationToken);
        var fallback = false;
        var candidate = state.ExcludedOption;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(300));
            // Simulates an external provider without sending question data to a third party.
            if (request.Mode == "timeout") await Task.Delay(Timeout.InfiniteTimeSpan, timeout.Token);
            if (request.Mode == "validation") candidate = -1;
            if (candidate != state.ExcludedOption)
            {
                fallback = true;
                logger.LogWarning("Request {RequestId} hint output failed validation; using stored-state fallback", requestId);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            fallback = true;
            logger.LogWarning("Request {RequestId} hint provider timed out; using stored-state fallback", requestId);
        }

        // A deadline or an answer may have arrived while the provider was running.
        await games.ReadHintState(code, userId, request.Round, cancellationToken);
        logger.LogInformation("Request {RequestId} served simulated hint for round {Round}; mode {Mode}; fallback {Fallback}",
            requestId, state.Round, request.Mode, fallback);
        return new HintResponse(state.Round, state.ExcludedOption, state.Text, fallback, request.Mode, requestId);
    }
}
