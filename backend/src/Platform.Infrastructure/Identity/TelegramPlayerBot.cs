using Microsoft.Extensions.Logging;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// What the players' bot does with one update (docs/THIET-KE-XAC-MINH-SDT.md §3, §4.3, §6.2). Only private chats with a person are
/// answered. A shared contact is taken only when it is the sharer's own number (<c>contact.user_id == from.id</c>, which Telegram
/// verified) and Vietnamese: the number gets a link code, which any account that asked for it may use — only the number's owner sees
/// it. A /start carrying the game's link of one request (client patch #64, §2.8) greets that account by name and the number it typed;
/// a sharer that came through it shares for that request (another number gets no code). Every other message gets the welcome and the
/// share button. The bot never tells anything about a number but the sharer's own, so it cannot be used to find out which numbers are
/// registered. Each update is claimed in the database before it is answered, so one Telegram sends again is answered once; the answer
/// goes out after the claim committed. No text of an update is logged: a /start's code stays out of every log.
/// </summary>
public sealed partial class TelegramPlayerBot(PhoneStore phones, TelegramBotApi api, TimeProvider time, ILogger<TelegramPlayerBot> logger, string? domain)
{
    /// <summary>Messages a Telegram user gets answered per minute; past it the bot keeps quiet (a flood gets no echo).</summary>
    public const int MessagesPerMinute = 20;

    private readonly Dictionary<long, Queue<DateTimeOffset>> _recent = [];
    private readonly Lock _gate = new();

    public async Task HandleAsync(string token, long botId, TelegramUpdate update, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (update.Message is not { From: { IsBot: false } from, Chat.Type: "private" } message || !Allow(from.Id))
        {
            return; // groups, channels, other bots, edits and floods: nothing to answer
        }

        if (message.Contact is not { } contact)
        {
            // The game's link: /start <code>. A bare /start, the old fixed "otp" (a client without #64) and any other text get the welcome.
            if (PhoneStarts.PayloadOf(message.Text) is { } payload && payload != PhoneStarts.Plain)
            {
                var opening = await phones.OpenStartAsync(botId, update.UpdateId, payload, from.Id, cancellationToken).ConfigureAwait(false);
                switch (opening.Fate)
                {
                    case StartFate.Greeted:
                        await ReplyAsync(
                            token, message.Chat.Id, PhoneBotWords.Greeting(opening.DisplayName!, PhoneNumbers.Hinted(opening.Phone!)),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    case StartFate.Spent:
                        await ReplyAsync(token, message.Chat.Id, PhoneBotWords.StartSpent, cancellationToken).ConfigureAwait(false);
                        break;
                    case StartFate.AlreadyHandled:
                        break;
                    default:
                        throw new InvalidOperationException($"A /start came to {opening.Fate}, which no answer is written for.");
                }

                return;
            }

            if (await phones.ClaimUpdateAsync(botId, update.UpdateId, cancellationToken).ConfigureAwait(false))
            {
                await ReplyAsync(token, message.Chat.Id, PhoneBotWords.Welcome(domain), cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        // Only the sharer's own number: a contact forwarded from the address book carries another user_id, or none.
        if (contact.UserId != from.Id)
        {
            await ClaimAndReplyAsync(token, botId, update.UpdateId, message.Chat.Id, PhoneBotWords.NotYours, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (PhoneNumbers.Normalize(contact.PhoneNumber) is not { } phone)
        {
            await ClaimAndReplyAsync(token, botId, update.UpdateId, message.Chat.Id, PhoneBotWords.NotVietnamese, cancellationToken).ConfigureAwait(false);
            return;
        }

        var issue = await phones
            .IssueLinkCodeAsync(new PhoneShare(botId, update.UpdateId, phone, from.Id, message.Chat.Id), cancellationToken)
            .ConfigureAwait(false);
        switch (issue.Fate)
        {
            case LinkCodeFate.Issued:
            {
                var failure = await ReplyAsync(
                    token, message.Chat.Id, PhoneBotWords.LinkCode(issue.Code!, PhoneNumbers.Hinted(phone), issue.DisplayName),
                    cancellationToken).ConfigureAwait(false);

                // Telegram surely did not deliver it: the code dies and does not hold the next one back. When it may have delivered it
                // (no answer, a 5xx), the code stays: the user may well be holding it.
                if (failure is { MayHaveActed: false })
                {
                    await phones.DropUndeliveredAsync(issue.CodeId, cancellationToken).ConfigureAwait(false);
                }

                break;
            }
            case LinkCodeFate.WrongNumber:
                await ReplyAsync(
                    token, message.Chat.Id, PhoneBotWords.WrongNumber(PhoneNumbers.Hinted(phone), PhoneNumbers.Hinted(issue.Asked!)),
                    cancellationToken).ConfigureAwait(false);
                break;
            case LinkCodeFate.LinkedElsewhere:
                await ReplyAsync(token, message.Chat.Id, PhoneBotWords.LinkedElsewhere, cancellationToken).ConfigureAwait(false);
                break;
            case LinkCodeFate.TooSoon:
                await ReplyAsync(token, message.Chat.Id, PhoneBotWords.TooSoon, cancellationToken).ConfigureAwait(false);
                break;
            case LinkCodeFate.TooMany:
                await ReplyAsync(token, message.Chat.Id, PhoneBotWords.TooMany, cancellationToken).ConfigureAwait(false);
                break;
            case LinkCodeFate.AlreadyHandled:
                break;
            default:
                throw new InvalidOperationException($"A shared number came to {issue.Fate}, which no answer is written for.");
        }
    }

    private async Task ClaimAndReplyAsync(string token, long botId, long updateId, long chatId, string text, CancellationToken cancellationToken)
    {
        if (await phones.ClaimUpdateAsync(botId, updateId, cancellationToken).ConfigureAwait(false))
        {
            await ReplyAsync(token, chatId, text, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Sends an answer with the share button; a failure is logged (its kind only) and returned, never thrown: it is the user's to ask again.</summary>
    private async Task<TelegramCallException?> ReplyAsync(string token, long chatId, string text, CancellationToken cancellationToken)
    {
        try
        {
            await api.SendMessageAsync(token, chatId, text, PhoneBotWords.ShareButton, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (TelegramCallException ex)
        {
            Log.ReplyFailed(logger, ex.Failure);
            return ex;
        }
    }

    private bool Allow(long userId)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (!_recent.TryGetValue(userId, out var times))
            {
                if (_recent.Count > 10_000)
                {
                    _recent.Clear(); // a bounded memory: forgetting who spoke is only lenient
                }

                _recent[userId] = times = new Queue<DateTimeOffset>();
            }

            while (times.Count > 0 && times.Peek() <= now - TimeSpan.FromMinutes(1))
            {
                times.Dequeue();
            }

            if (times.Count >= MessagesPerMinute)
            {
                return false;
            }

            times.Enqueue(now);
            return true;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "The players' bot could not answer a chat: {Failure}")]
        public static partial void ReplyFailed(ILogger logger, TelegramFailure failure);
    }
}
