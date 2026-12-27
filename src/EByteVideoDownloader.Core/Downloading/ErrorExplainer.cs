namespace EByteVideoDownloader.Core.Downloading;

public interface IErrorExplainer
{
    /// <summary>Переводит частые ошибки на понятный язык; незнакомые возвращает как есть.</summary>
    string? Explain(string? error);
}

/// <summary>Набор правил «если в ошибке есть X — объяснить так». Новое правило — одна строка в списке.</summary>
public sealed class ErrorExplainer : IErrorExplainer
{
    private sealed record Rule(Func<string, bool> Matches, Func<string> Message);

    private readonly Rule[] _rules;

    public ErrorExplainer(Func<bool> isSignedIn, bool hasDeno)
    {
        static Func<string, bool> Has(params string[] parts) =>
            error => parts.Any(p => error.Contains(p, StringComparison.OrdinalIgnoreCase));

        _rules = new[]
        {
            new Rule(e => Has("confirm you")(e) && Has("not a bot")(e),
                () => Loc.T(isSignedIn() ? "Error_BotSignedIn" : "Error_Bot")),
            new Rule(Has("Sign in to confirm your age", "age-restricted"),
                () => Loc.T(isSignedIn() ? "Error_AgeSignedIn" : "Error_Age")),
            new Rule(Has("Private video"), () => Loc.T("Error_Private")),
            new Rule(Has("members-only", "Join this channel"), () => Loc.T("Error_Members")),
            new Rule(Has("HTTP Error 429"), () => Loc.T("Error_429")),
            new Rule(Has("Requested format is not available"), () => Loc.T(hasDeno ? "Error_NoFormat" : "Error_NoDeno")),
        };
    }

    public string? Explain(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
            return error;
        return _rules.FirstOrDefault(r => r.Matches(error))?.Message() ?? error;
    }
}
