using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Scanlink.Host;

/// <summary>
/// Оповещение в Телеграм. Токен бота читается из окружения и в репозиторий не пишется.
/// Номер чата либо тоже из окружения, либо запоминается после первого /start.
/// </summary>
public sealed class TelegramDoor
{
    public const string TokenVariable = "SCANLINK_TELEGRAM_BOT_TOKEN";
    public const string ChatVariable = "SCANLINK_TELEGRAM_CHAT_ID";

    private readonly HttpClient http;
    private readonly string? token;
    private readonly string? chatFromEnvironment;
    private readonly string chatPath;
    private readonly object gate = new();

    public TelegramDoor(HttpClient http, string? token, string? chatFromEnvironment, string chatPath)
    {
        this.http = http;
        this.token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        this.chatFromEnvironment = string.IsNullOrWhiteSpace(chatFromEnvironment) ? null : chatFromEnvironment.Trim();
        this.chatPath = chatPath;
    }

    public bool HasToken => token is not null;

    public bool HasChat => ChatId() is not null;

    /// <summary>Отправляет сообщение и возвращает его номер в чате.</summary>
    public async Task<long?> Send(string text, CancellationToken cancellation, TelegramButton[][]? rows = null)
    {
        var chat = ChatId();
        if (token is null || chat is null)
            return null;

        var fields = new Dictionary<string, string>
        {
            ["chat_id"] = chat,
            ["text"] = text,
        };
        if (rows is { Length: > 0 })
            fields["reply_markup"] = Markup(rows);
        using var body = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync(Address("sendMessage"), body, cancellation);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Telegram {(int)response.StatusCode}");
        return SentMessageId(await response.Content.ReadAsStringAsync(cancellation));
    }

    /// <summary>
    /// Убирает из чата сообщения закрытого запроса. Телеграм удаляет только сообщения моложе 48 часов,
    /// старое сообщение бота вместо этого теряет кнопки и получает текст «Запрос закрыт.».
    /// </summary>
    public async Task Retire(IReadOnlyList<long> messages, CancellationToken cancellation)
    {
        var chat = ChatId();
        if (token is null || chat is null)
            return;

        foreach (var message in messages)
        {
            try
            {
                var id = message.ToString(CultureInfo.InvariantCulture);
                using (var remove = new FormUrlEncodedContent(new Dictionary<string, string> { ["chat_id"] = chat, ["message_id"] = id }))
                using (var removed = await http.PostAsync(Address("deleteMessage"), remove, cancellation))
                {
                    if (removed.IsSuccessStatusCode)
                        continue;
                }

                using var edit = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["chat_id"] = chat,
                    ["message_id"] = id,
                    ["text"] = "Запрос закрыт.",
                });
                using var edited = await http.PostAsync(Address("editMessageText"), edit, cancellation);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
            }
        }
    }

    public static long? SentMessageId(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("result", out var result)
                && result.TryGetProperty("message_id", out var id)
                && id.TryGetInt64(out var value)
                    ? value
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task Answer(string callbackId, CancellationToken cancellation)
    {
        if (token is null || string.IsNullOrEmpty(callbackId))
            return;
        try
        {
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["callback_query_id"] = callbackId,
            });
            using var response = await http.PostAsync(Address("answerCallbackQuery"), body, cancellation);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
        }
    }

    public async Task<IReadOnlyList<TelegramUpdate>> Poll(CancellationToken cancellation)
    {
        var chat = Chat();
        if (token is null || chat is null)
            return [];

        using var response = await http.GetAsync(UpdatesAddress(), cancellation);
        if (!response.IsSuccessStatusCode)
            return [];
        var json = await response.Content.ReadAsStringAsync(cancellation);
        var updates = ReadUpdates(json, chat.Value, out var offset);
        if (offset is not null)
            RememberOffset(offset.Value);
        return updates;
    }

    public async Task<bool> PollStart(CancellationToken cancellation)
    {
        if (token is null || HasChat)
            return HasChat;

        using var response = await http.GetAsync(UpdatesAddress(), cancellation);
        if (!response.IsSuccessStatusCode)
            return false;
        var json = await response.Content.ReadAsStringAsync(cancellation);
        if (!TryTakeStart(json, out var chat, out var offset))
        {
            if (offset is not null)
                RememberOffset(offset.Value);
            return false;
        }

        Remember(chat);
        if (offset is not null)
            RememberOffset(offset.Value);
        return true;
    }

    public void Remember(long chat)
    {
        if (chat <= 0 || chatFromEnvironment is not null)
            return;
        var directory = Path.GetDirectoryName(chatPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = chatPath + ".tmp";
        File.WriteAllText(temp, chat.ToString(CultureInfo.InvariantCulture));
        File.Move(temp, chatPath, overwrite: true);
    }

    public static IReadOnlyList<TelegramUpdate> ReadUpdates(string json, long chatId, out long? nextOffset)
    {
        nextOffset = null;
        var list = new List<TelegramUpdate>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
                return list;
            foreach (var update in result.EnumerateArray())
            {
                if (update.TryGetProperty("update_id", out var id) && id.TryGetInt64(out var updateId))
                    nextOffset = updateId + 1;
                if (update.TryGetProperty("callback_query", out var query))
                {
                    if (!SameChat(query, chatId))
                        continue;
                    var data = query.TryGetProperty("data", out var dataValue) ? dataValue.GetString() : null;
                    var queryId = query.TryGetProperty("id", out var idValue) ? idValue.GetString() : null;
                    long? pressed = query.TryGetProperty("message", out var source) ? MessageId(source) : null;
                    if (!string.IsNullOrEmpty(data))
                        list.Add(new TelegramUpdate(null, data, queryId, pressed));
                    continue;
                }

                if (!update.TryGetProperty("message", out var message) || !SameChat(message, chatId))
                    continue;
                if (!message.TryGetProperty("text", out var text) || text.GetString() is not string words || words.Length == 0)
                    continue;
                if (words.StartsWith('/'))
                    continue;
                list.Add(new TelegramUpdate(words, null, null, MessageId(message)));
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return list;
    }

    public static bool TryTakeStart(string json, out long chat, out long? nextOffset)
    {
        chat = 0;
        nextOffset = null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
                return false;
            long? found = null;
            foreach (var update in result.EnumerateArray())
            {
                if (update.TryGetProperty("update_id", out var id) && id.TryGetInt64(out var updateId))
                    nextOffset = updateId + 1;
                if (found is not null || !update.TryGetProperty("message", out var message))
                    continue;
                if (!message.TryGetProperty("text", out var text) || text.GetString() is not string words || !words.StartsWith("/start", StringComparison.Ordinal))
                    continue;
                if (!message.TryGetProperty("chat", out var room))
                    continue;
                if (!room.TryGetProperty("type", out var type) || type.GetString() != "private")
                    continue;
                if (room.TryGetProperty("id", out var roomId) && roomId.TryGetInt64(out var roomValue) && roomValue > 0)
                    found = roomValue;
            }

            if (found is null)
                return false;
            chat = found.Value;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static long? MessageId(JsonElement message) =>
        message.TryGetProperty("message_id", out var id) && id.TryGetInt64(out var value) ? value : null;

    private static bool SameChat(JsonElement message, long chatId)
    {
        if (!message.TryGetProperty("chat", out var room) && message.TryGetProperty("message", out var nested))
            return SameChat(nested, chatId);
        if (!message.TryGetProperty("chat", out room))
            return false;
        return room.TryGetProperty("id", out var roomId) && roomId.TryGetInt64(out var value) && value == chatId;
    }

    private static string Markup(TelegramButton[][] rows)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("inline_keyboard");
            writer.WriteStartArray();
            foreach (var row in rows)
            {
                writer.WriteStartArray();
                foreach (var button in row)
                {
                    writer.WriteStartObject();
                    writer.WriteString("text", button.Label);
                    writer.WriteString("callback_data", button.Data);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private long? Chat()
    {
        var text = ChatId();
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var chat) && chat > 0
            ? chat
            : null;
    }

    private string? ChatId()
    {
        if (chatFromEnvironment is not null)
            return chatFromEnvironment;
        lock (gate)
        {
            if (!File.Exists(chatPath))
                return null;
            var text = File.ReadAllText(chatPath).Trim();
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var chat) && chat > 0
                ? text
                : null;
        }
    }

    private void RememberOffset(long offset)
    {
        lock (gate)
        {
            var path = chatPath + ".offset";
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(path, offset.ToString(CultureInfo.InvariantCulture));
        }
    }

    private long SavedOffset()
    {
        var path = chatPath + ".offset";
        if (!File.Exists(path))
            return 0;
        return long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var offset)
            ? offset
            : 0;
    }

    private Uri Address(string method) => new($"https://api.telegram.org/bot{token}/{method}");

    private Uri UpdatesAddress() => new($"https://api.telegram.org/bot{token}/getUpdates?timeout=25&offset={SavedOffset().ToString(CultureInfo.InvariantCulture)}");
}

public readonly record struct TelegramButton(string Label, string Data);

public sealed record TelegramUpdate(string? Text, string? CallbackData, string? CallbackId, long? MessageId = null);

public sealed class TelegramLink : BackgroundService
{
    private readonly TelegramDoor door;
    private readonly PracticeDoor practice;
    private readonly YanDesk desk;
    private readonly ILogger<TelegramLink> log;

    public TelegramLink(TelegramDoor door, PracticeDoor practice, YanDesk desk, ILogger<TelegramLink> log)
    {
        this.door = door;
        this.practice = practice;
        this.desk = desk;
        this.log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!door.HasToken)
            return;

        if (!door.HasChat)
        {
            log.LogInformation("Телеграм ждёт /start.");
            while (!stoppingToken.IsCancellationRequested && !door.HasChat)
            {
                try
                {
                    if (await door.PollStart(stoppingToken))
                    {
                        await door.Send("Подключено. Сюда будут приходить новые запросы на ЭЭГ.", stoppingToken);
                        log.LogInformation("Телеграм подключён.");
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                }
            }
        }

        log.LogInformation("Телеграм слушает ответы.");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                foreach (var update in await door.Poll(stoppingToken))
                    await Reply(update, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task Reply(TelegramUpdate update, CancellationToken cancellation)
    {
        DeskReply? reply = null;
        if (update.CallbackData is not null)
        {
            if (update.CallbackId is not null)
                await door.Answer(update.CallbackId, cancellation);
            reply = desk.OnCallback(update.CallbackData, practice, DateTimeOffset.UtcNow);
        }
        else if (update.Text is not null)
        {
            reply = desk.OnText(update.Text, practice, DateTimeOffset.UtcNow);
        }

        if (reply is null)
            return;
        if (reply.Study is not null)
            practice.RememberTelegram(reply.Study, update.MessageId);
        if (reply.Study is not null && reply.Closed)
            await door.Retire(practice.TakeTelegram(reply.Study), cancellation);
        var sent = await door.Send(reply.Text, cancellation, reply.Rows);
        if (reply.Study is not null && !reply.Closed)
            practice.RememberTelegram(reply.Study, sent);
    }
}
