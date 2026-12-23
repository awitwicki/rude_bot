namespace RudeBot.Services.Ai;

/// <summary>
/// Готує слова від моделі до пошуку підрядком: фрази розбиває на слова, а в кирилічних слів
/// зрізає голосні в кінці, щоб «тесла» знаходила і «теслу», і «тесли».
/// </summary>
public static class SearchTerms
{
    public const int MaxTerms = 10;

    private const int MinWordInPhrase = 3;
    private const int MinStemLength = 4;
    private const string TrailingLetters = "аеєиіїйоуюяь";

    private static readonly char[] Separators =
        " \t\r\n,;.!?\"«»()".ToCharArray();

    public static IReadOnlyList<string> Normalize(IEnumerable<string> keywords) =>
        keywords
            .SelectMany(SplitPhrase)
            .Select(Stem)
            .Distinct()
            .Take(MaxTerms)
            .ToList();

    private static IEnumerable<string> SplitPhrase(string keyword)
    {
        var words = keyword.ToLowerInvariant()
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (words.Length <= 1) return words;

        // «на», «що» і подібне у фразі збіглися б майже з кожним повідомленням
        var meaningful = words.Where(w => w.Length >= MinWordInPhrase).ToArray();

        return meaningful.Length > 0 ? meaningful : words;
    }

    private static string Stem(string word)
    {
        var length = word.Length;

        while (length > MinStemLength && TrailingLetters.Contains(word[length - 1])) length--;

        return word[..length];
    }
}
