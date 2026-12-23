using System.Text;
using RudeBot.Domain.Resources;
using RudeBot.Services.ChatContextService;

namespace RudeBot.Services.Ai;

/// <summary>
/// Збирає промпт для моделі. Тексти профілів сюди навмисно не потрапляють —
/// модель дістає їх сама через ChatRagTool, коли вони справді потрібні.
/// </summary>
public static class AiPromptBuilder
{
    public const int MaxReplyLength = 1000;

    public static string Build(
        AiRequest request,
        IReadOnlyList<ChatContextMessage> context,
        IReadOnlyList<RosterEntry> roster,
        long botUserId,
        long? creatorId,
        DateTime nowUtc)
    {
        var basePrompt = creatorId.HasValue && request.UserId == creatorId.Value
            ? Resources.AiPromptCreator
            : Resources.AiPrompt;

        var sb = new StringBuilder();
        sb.Append(basePrompt).Append("\n\n");
        sb.Append("Зараз ").Append(ChatTime.Format(nowUtc)).Append(" за Києвом.\n\n");

        if (roster.Count > 0)
        {
            sb.Append("Учасники цього чату:\n");

            foreach (var entry in roster)
            {
                sb.Append(entry.DisplayName);

                if (entry.Aliases.Count > 0)
                {
                    sb.Append(" (").Append(string.Join(", ", entry.Aliases)).Append(')');
                }

                sb.Append('\n');
            }

            sb.Append('\n');
        }

        sb.Append("Нижче лише кілька останніх повідомлень, а вся історія чату доступна через функції. ")
          .Append("Якщо питають про людину (характер, статистика, що писала), про тему, подію чи певний час, ")
          .Append("а в контексті відповіді немає — виклич відповідну функцію, не вигадуй. ")
          .Append("Якщо пошук нічого не дав, спробуй ще раз з іншими словами; якщо й тоді порожньо — ")
          .Append("чесно скажи, що такого в чаті не знайшов.\n\n");

        if (context.Count > 0)
        {
            sb.Append("Контекст останніх повідомлень в чаті (рядки з позначкою [твоя відповідь] — ")
              .Append("це повідомлення, які ти, надіслав раніше):\n");

            foreach (var msg in context)
            {
                if (msg.CreatedAt is { } createdAt)
                {
                    sb.Append('[').Append(ChatTime.Format(createdAt)).Append("] ");
                }

                if (msg.UserId == botUserId)
                {
                    sb.Append("[твоя відповідь] ");
                }

                sb.Append(msg.UserName).Append(": ").Append(msg.Text).Append('\n');
            }

            sb.Append('\n');
        }

        if (request.ReplyTo is { } reply)
        {
            sb.Append(request.UserName).Append(" відповідає на ");

            if (reply.UserId == botUserId)
            {
                sb.Append("твоє попереднє повідомлення");
            }
            else
            {
                sb.Append("повідомлення від ").Append(reply.UserName);
            }

            sb.Append(":\n").Append(Truncate(reply.Text)).Append('\n');

            if (!string.IsNullOrWhiteSpace(reply.Quote))
            {
                sb.Append("Виділена цитата з нього:\n").Append(Truncate(reply.Quote)).Append('\n');
            }

            sb.Append('\n');
        }

        sb.Append("Повідомлення від ").Append(request.UserName).Append(":\n").Append(request.Text);

        return sb.ToString();
    }

    private static string Truncate(string text) =>
        text.Length <= MaxReplyLength ? text : text[..MaxReplyLength] + "…";
}
