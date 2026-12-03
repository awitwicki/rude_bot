namespace RudeBot.Services.AiRequestLimiter;

/// <summary>
/// In-memory ліміт: не більше N запитів до AI на користувача на чат за ковзні 24 години.
/// Після рестарту бота ліміти скидаються — для антиспаму цього достатньо.
/// </summary>
public class AiRequestLimiter : IAiRequestLimiter
{
    public const int DefaultLimit = 10;

    private static readonly TimeSpan Window = TimeSpan.FromHours(24);

    private readonly Func<DateTime> _utcNow;
    private readonly Dictionary<(long ChatId, long UserId), List<DateTime>> _requests = new();
    private readonly object _lock = new();

    public int Limit { get; }

    public AiRequestLimiter(int limit = DefaultLimit) : this(limit, () => DateTime.UtcNow)
    {
    }

    internal AiRequestLimiter(int limit, Func<DateTime> utcNow)
    {
        Limit = limit > 0 ? limit : DefaultLimit;
        _utcNow = utcNow;
    }

    public bool TryAcquire(long chatId, long userId, out TimeSpan retryAfter)
    {
        var now = _utcNow();
        var windowStart = now - Window;

        lock (_lock)
        {
            // Drop expired timestamps (and empty users) so the dictionary doesn't grow forever
            foreach (var (key, timestamps) in _requests.ToList())
            {
                timestamps.RemoveAll(x => x <= windowStart);

                if (timestamps.Count == 0)
                {
                    _requests.Remove(key);
                }
            }

            if (!_requests.TryGetValue((chatId, userId), out var used))
            {
                used = new List<DateTime>();
                _requests[(chatId, userId)] = used;
            }

            if (used.Count >= Limit)
            {
                // Timestamps are appended in order, so the first one frees up soonest
                retryAfter = used[0] + Window - now;
                return false;
            }

            used.Add(now);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    public void Release(long chatId, long userId)
    {
        lock (_lock)
        {
            if (_requests.TryGetValue((chatId, userId), out var used) && used.Count > 0)
            {
                used.RemoveAt(used.Count - 1);
            }
        }
    }

    /// <summary>
    /// "5 год 12 хв" / "3 год" / "12 хв". Округлює вгору до хвилини, щоб не обіцяти "0 хв".
    /// </summary>
    public static string FormatRetryAfter(TimeSpan retryAfter)
    {
        var totalMinutes = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes));
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;

        if (hours == 0) return $"{minutes} хв";

        return minutes == 0 ? $"{hours} год" : $"{hours} год {minutes} хв";
    }
}
