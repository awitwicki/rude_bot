using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using RudeBot.Database;
using RudeBot.Domain;
using RudeBot.Models;

namespace RudeBot.Services;

public class ChatMessageRepository : IChatMessageRepository
{
    private readonly DataContext _dbContext;

    public ChatMessageRepository(DataContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(ChatMessage message)
    {
        _dbContext.ChatMessages.Add(message);
        await _dbContext.SaveChangesAsync();
    }

    public async Task<List<ChatMessage>> GetLastNAsync(long chatId, int count, bool sanitizeCommands = true)
    {
        var query = _dbContext.ChatMessages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId);

        query = ExcludeCommands(query, sanitizeCommands);

        var rows = await query
            .OrderByDescending(m => m.CreatedAt)
            .Take(count)
            .ToListAsync();

        rows.Reverse();
        return rows;
    }

    public async Task<List<ChatMessage>> GetSinceAsync(long chatId, DateTime since)
    {
        return await _dbContext.ChatMessages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId && m.CreatedAt > since && m.UserId != Consts.BotUserId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<ChatMessage>> GetLastNByUserAsync(long chatId, long userId, int count, bool sanitizeCommands = true)
    {
        var query = _dbContext.ChatMessages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId && m.UserId == userId);

        query = ExcludeCommands(query, sanitizeCommands);

        return await query
            .OrderByDescending(m => m.CreatedAt)
            .Take(count)
            .ToListAsync();
    }

    public Task<List<ChatMessage>> SearchAsync(long chatId, ChatMessageSearch search) =>
        BuildSearchQuery(_dbContext.ChatMessages, chatId, search).ToListAsync();

    internal static IQueryable<ChatMessage> BuildSearchQuery(
        IQueryable<ChatMessage> messages, long chatId, ChatMessageSearch search)
    {
        var botUserId = Consts.BotUserId;

        var rows = messages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId && m.UserId != botUserId);

        rows = ExcludeCommands(rows, true);

        if (search.UserId is { } userId) rows = rows.Where(m => m.UserId == userId);
        if (search.FromUtc is { } from) rows = rows.Where(m => m.CreatedAt >= from);
        if (search.ToUtc is { } to) rows = rows.Where(m => m.CreatedAt < to);
        if (search.ExcludeMessageId is { } excluded) rows = rows.Where(m => m.MessageId != excluded);

        var terms = search.Terms
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim().ToLowerInvariant())
            .Distinct()
            .ToArray();

        if (terms.Length == 0)
        {
            return rows
                .OrderByDescending(m => m.CreatedAt)
                .Take(search.Count);
        }

        var (anyTermMatches, matchedTermsCount) = BuildTermExpressions(terms);

        return rows
            .Where(anyTermMatches)
            .OrderBy(m => m.Text.ToLower().StartsWith("кіт ") ? 1 : 0)
            .ThenByDescending(matchedTermsCount)
            .ThenByDescending(m => m.CreatedAt)
            .Take(search.Count);
    }

    /// <summary>
    /// «t1 OR t2 OR ...» і «скільки з них збіглося». Будуємо руками, бо terms.Any(...) і terms.Count(...)
    /// у запиті перекладає не кожен провайдер EF (in-memory у тестах — ні).
    /// </summary>
    private static (Expression<Func<ChatMessage, bool>> Any, Expression<Func<ChatMessage, int>> Count)
        BuildTermExpressions(IReadOnlyList<string> terms)
    {
        var message = Expression.Parameter(typeof(ChatMessage), "m");
        var lowerText = Expression.Call(
            Expression.Property(message, nameof(ChatMessage.Text)), nameof(string.ToLower), Type.EmptyTypes);

        Expression any = Expression.Constant(false);
        Expression count = Expression.Constant(0);

        foreach (var term in terms)
        {
            // Доступ до поля замикання, а не константа: так EF зробить із терміна SQL-параметр
            Expression<Func<string>> parameter = () => term;
            var contains = Expression.Call(lowerText, nameof(string.Contains), Type.EmptyTypes, parameter.Body);

            any = Expression.OrElse(any, contains);
            count = Expression.Add(count, Expression.Condition(contains, Expression.Constant(1), Expression.Constant(0)));
        }

        return (Expression.Lambda<Func<ChatMessage, bool>>(any, message),
            Expression.Lambda<Func<ChatMessage, int>>(count, message));
    }

    public async Task<List<ChatMessage>> GetAroundAsync(ChatMessage message, int countEachSide, TimeSpan maxGap)
    {
        var earliest = message.CreatedAt - maxGap;
        var latest = message.CreatedAt + maxGap;

        var nearby = ExcludeCommands(
            _dbContext.ChatMessages.AsNoTracking().Where(m => m.ChatId == message.ChatId), true);

        // Час може збігатися до секунди, тому порядок у межах однакового часу задає Id
        var before = await nearby
            .Where(m => m.CreatedAt >= earliest)
            .Where(m => m.CreatedAt < message.CreatedAt || (m.CreatedAt == message.CreatedAt && m.Id < message.Id))
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Take(countEachSide)
            .ToListAsync();

        var after = await nearby
            .Where(m => m.CreatedAt <= latest)
            .Where(m => m.CreatedAt > message.CreatedAt || (m.CreatedAt == message.CreatedAt && m.Id > message.Id))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Take(countEachSide)
            .ToListAsync();

        before.Reverse();
        before.AddRange(after);
        return before;
    }

    private static IQueryable<ChatMessage> ExcludeCommands(IQueryable<ChatMessage> query, bool sanitizeCommands)
    {
        return sanitizeCommands
            ? query.Where(m => !EF.Functions.Like(m.Text, "/%"))
            : query;
    }
}
