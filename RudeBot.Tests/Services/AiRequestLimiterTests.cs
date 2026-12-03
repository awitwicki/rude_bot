using RudeBot.Services.AiRequestLimiter;

namespace RudeBot.Tests.Services;

public class AiRequestLimiterTests
{
    private DateTime _now = new(2026, 10, 29, 10, 0, 0, DateTimeKind.Utc);

    private AiRequestLimiter CreateLimiter(int limit = 3) => new(limit, () => _now);

    [Fact]
    public void TryAcquire_AllowsUpToLimitThenRejects()
    {
        var limiter = CreateLimiter(limit: 3);

        Assert.True(limiter.TryAcquire(1, 7, out _));
        Assert.True(limiter.TryAcquire(1, 7, out _));
        Assert.True(limiter.TryAcquire(1, 7, out _));
        Assert.False(limiter.TryAcquire(1, 7, out _));
    }

    [Fact]
    public void TryAcquire_DefaultLimitIsTen()
    {
        var limiter = new AiRequestLimiter();

        Assert.Equal(10, limiter.Limit);

        for (var i = 0; i < 10; i++)
        {
            Assert.True(limiter.TryAcquire(1, 7, out _));
        }

        Assert.False(limiter.TryAcquire(1, 7, out _));
    }

    [Fact]
    public void TryAcquire_WhenRejected_ReportsTimeUntilOldestSlotFrees()
    {
        var limiter = CreateLimiter(limit: 2);

        limiter.TryAcquire(1, 7, out _);
        _now = _now.AddHours(1);
        limiter.TryAcquire(1, 7, out _);
        _now = _now.AddHours(4);

        Assert.False(limiter.TryAcquire(1, 7, out var retryAfter));
        Assert.Equal(TimeSpan.FromHours(19), retryAfter);
    }

    [Fact]
    public void TryAcquire_SlotFreesAfter24Hours()
    {
        var limiter = CreateLimiter(limit: 2);

        limiter.TryAcquire(1, 7, out _);
        _now = _now.AddHours(1);
        limiter.TryAcquire(1, 7, out _);

        _now = _now.AddHours(23);
        Assert.True(limiter.TryAcquire(1, 7, out _));
        Assert.False(limiter.TryAcquire(1, 7, out _));
    }

    [Fact]
    public void TryAcquire_IsPerUserAndPerChat()
    {
        var limiter = CreateLimiter(limit: 1);

        Assert.True(limiter.TryAcquire(1, 7, out _));
        Assert.True(limiter.TryAcquire(1, 8, out _));
        Assert.True(limiter.TryAcquire(2, 7, out _));
        Assert.False(limiter.TryAcquire(1, 7, out _));
    }

    [Fact]
    public void Release_ReturnsOneSlot()
    {
        var limiter = CreateLimiter(limit: 2);

        limiter.TryAcquire(1, 7, out _);
        limiter.TryAcquire(1, 7, out _);
        limiter.Release(1, 7);

        Assert.True(limiter.TryAcquire(1, 7, out _));
        Assert.False(limiter.TryAcquire(1, 7, out _));
    }

    [Fact]
    public void Release_WithoutAcquire_DoesNothing()
    {
        var limiter = CreateLimiter(limit: 1);

        limiter.Release(1, 7);

        Assert.True(limiter.TryAcquire(1, 7, out _));
        Assert.False(limiter.TryAcquire(1, 7, out _));
    }

    [Theory]
    [InlineData(0, 0, 10, "1 хв")]
    [InlineData(0, 12, 0, "12 хв")]
    [InlineData(0, 12, 1, "13 хв")]
    [InlineData(3, 0, 0, "3 год")]
    [InlineData(5, 12, 0, "5 год 12 хв")]
    [InlineData(23, 59, 30, "24 год")]
    public void FormatRetryAfter_FormatsHoursAndMinutes(int hours, int minutes, int seconds, string expected)
    {
        Assert.Equal(expected, AiRequestLimiter.FormatRetryAfter(new TimeSpan(hours, minutes, seconds)));
    }
}
