using System.Net;
using Scanlink.Host;

namespace Scanlink.Host.Tests;

public class StudyNoticeTests
{
    [Theory]
    [InlineData(15, 500)]
    [InlineData(20, 500)]
    [InlineData(39, 500)]
    [InlineData(60, 2500)]
    [InlineData(4 * 60, 2500)]
    [InlineData(6 * 60, 4000)]
    [InlineData(9 * 60, 4000)]
    [InlineData(24 * 60, 8000)]
    [InlineData(23 * 60 + 30, 8000)]
    [InlineData(24 * 60 + 30, 8000)]
    public void Known_lengths_use_the_price_list(int minutes, int rubles)
    {
        Assert.Equal(rubles, StudyNotice.Rubles(minutes));
    }

    [Theory]
    [InlineData(14)]
    [InlineData(40)]
    [InlineData(59)]
    [InlineData(5 * 60)]
    [InlineData(10 * 60)]
    [InlineData(23 * 60)]
    [InlineData(25 * 60)]
    public void Lengths_outside_the_list_have_no_price(int minutes)
    {
        Assert.Null(StudyNotice.Rubles(minutes));
    }

    [Fact]
    public void Private_notice_names_the_price_and_not_the_person()
    {
        var text = StudyNotice.Compose(false, "Иванов Иван", 20 * 60, 16);

        Assert.Contains("Частное лицо.", text);
        Assert.Contains("20 мин, 16 кан., без видео.", text);
        Assert.Contains("По прайсу 500 ₽. Выберите срок.", text);
        Assert.DoesNotContain("Иванов", text);
    }

    [Fact]
    public void Organization_notice_uses_its_signature()
    {
        var text = StudyNotice.Compose(true, "Клиника Сон", 6 * 3600, 20);

        Assert.Contains("Организация: Клиника Сон.", text);
        Assert.Contains("6 ч, 20 кан., без видео.", text);
        Assert.Contains("По прайсу 4000 ₽.", text);
        Assert.DoesNotContain("Подтвердить", text);
    }

    [Fact]
    public void Length_outside_the_list_asks_for_a_handwritten_price()
    {
        var text = StudyNotice.Compose(false, null, 8 * 60, 8);

        Assert.Contains("8 мин, 8 кан., без видео.", text);
        Assert.Contains("Длина вне прайса. Выберите срок, затем напишите цену.", text);
    }

    [Fact]
    public void Comment_is_appended_and_a_blank_one_is_left_out()
    {
        var text = StudyNotice.Compose(false, null, 20 * 60, 8, "  повтор через неделю  ");
        var blank = StudyNotice.Compose(false, null, 20 * 60, 8, "   ");

        Assert.Contains("Комментарий: повтор через неделю", text);
        Assert.DoesNotContain("Комментарий", blank);
    }

    [Fact]
    public void Unreadable_file_does_not_invent_a_price()
    {
        var text = StudyNotice.Compose(false, null, null, null);

        Assert.Contains("Файл не разобрался. Цену нужно вписать в кабинете.", text);
        Assert.DoesNotContain("₽", text);
    }

    [Fact]
    public void Start_message_remembers_only_a_private_chat()
    {
        const string json = """
            {"ok":true,"result":[
              {"update_id":4,"message":{"text":"привет","chat":{"id":9,"type":"private"}}},
              {"update_id":5,"message":{"text":"/start","chat":{"id":42,"type":"group"}}},
              {"update_id":6,"message":{"text":"/start payload","chat":{"id":77,"type":"private"}}}
            ]}
            """;

        var taken = TelegramDoor.TryTakeStart(json, out var chat, out var offset);

        Assert.True(taken);
        Assert.Equal(77, chat);
        Assert.Equal(7, offset);
    }

    [Fact]
    public async Task Send_posts_the_notice_without_dropping_the_study_when_unconfigured()
    {
        var handler = new RecordingHandler();
        var door = new TelegramDoor(new HttpClient(handler), null, null, Path.Combine(Path.GetTempPath(), "scanlink-telegram-missing.chat"));

        await door.Send("Новый запрос", CancellationToken.None);

        Assert.Null(handler.Last);
    }

    [Fact]
    public async Task Send_posts_chat_and_text()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-telegram-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var handler = new RecordingHandler();
        var door = new TelegramDoor(new HttpClient(handler), "token-test", "555", Path.Combine(directory, "telegram.chat"));

        await door.Send("Новый запрос на ЭЭГ.", CancellationToken.None);

        Assert.NotNull(handler.Last);
        Assert.EndsWith("/sendMessage", handler.Last.RequestUri!.AbsolutePath);
        var decoded = System.Net.WebUtility.UrlDecode(handler.Body);
        Assert.Contains("chat_id=555", decoded);
        Assert.Contains("Новый запрос на ЭЭГ.", decoded);
    }

    [Fact]
    public async Task Send_posts_the_wait_buttons_on_the_same_message()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-telegram-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var handler = new RecordingHandler();
        var door = new TelegramDoor(new HttpClient(handler), "token-test", "555", Path.Combine(directory, "telegram.chat"));
        var id = new string('c', 32);

        await door.Send("Новый запрос на ЭЭГ.", CancellationToken.None, StudyReply.WaitRows(id));

        var decoded = System.Net.WebUtility.UrlDecode(handler.Body);
        Assert.Contains("inline_keyboard", decoded);
        Assert.Contains("a:" + id + ":30", decoded);
        Assert.Contains("a:" + id + ":x", decoded);
    }

    [Fact]
    public void Incoming_button_and_number_are_read_from_the_saved_chat_only()
    {
        var id = new string('b', 32);
        var json = """
            {"ok":true,"result":[
              {"update_id":8,"callback_query":{"id":"cb","data":"a:ID:60","message":{"message_id":40,"chat":{"id":77,"type":"private"}}}},
              {"update_id":9,"message":{"message_id":41,"text":"4","chat":{"id":77,"type":"private"}}},
              {"update_id":10,"message":{"text":"/start","chat":{"id":77,"type":"private"}}},
              {"update_id":11,"callback_query":{"id":"no","data":"a:ID:30","message":{"chat":{"id":5,"type":"private"}}}}
            ]}
            """.Replace("ID", id);

        var updates = TelegramDoor.ReadUpdates(json, 77, out var offset);

        Assert.Equal(12, offset);
        Assert.Equal(2, updates.Count);
        Assert.Equal($"a:{id}:60", updates[0].CallbackData);
        Assert.Equal("cb", updates[0].CallbackId);
        Assert.Equal(40, updates[0].MessageId);
        Assert.Equal("4", updates[1].Text);
        Assert.Equal(41, updates[1].MessageId);
    }

    [Fact]
    public void One_hour_is_phrased_and_a_custom_number_of_hours_too()
    {
        Assert.Equal("около часа", StudyReply.About(60));
        Assert.Equal("около 30 минут", StudyReply.About(30));
        Assert.Equal("около 4 часов", StudyReply.About(4 * 60));
        Assert.Equal("около 11 часов", StudyReply.About(11 * 60));
        Assert.Equal("около 21 часа", StudyReply.About(21 * 60));
        Assert.Contains("около часа", StudyReply.Sentence(60, 500));
        Assert.Contains("500 ₽", StudyReply.Sentence(60, 500));
    }

    [Fact]
    public void A_private_notice_carries_the_wait_buttons()
    {
        var id = new string('a', 32);
        var rows = StudyReply.WaitRows(id);
        var parsed = StudyReply.TryWait(rows[0][1].Data, out var study, out var minutes);
        var other = StudyReply.TryWait(rows[1][1].Data, out _, out var custom);

        Assert.True(parsed);
        Assert.Equal(id, study);
        Assert.Equal(60, minutes);
        Assert.True(other);
        Assert.Null(custom);
        Assert.False(StudyReply.TryWait("a:zz:60", out _, out _));
    }

    [Fact]
    public async Task Send_returns_the_message_number_for_later_removal()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-telegram-" + Guid.NewGuid().ToString("N"));
        var handler = new RecordingHandler();
        var door = new TelegramDoor(new HttpClient(handler), "token-test", "555", Path.Combine(directory, "telegram.chat"));

        var sent = await door.Send("Новый запрос на ЭЭГ.", CancellationToken.None);

        Assert.Equal(321, sent);
        Assert.Null(TelegramDoor.SentMessageId("""{"ok":false}"""));
    }

    [Fact]
    public async Task Closed_request_is_deleted_and_an_old_one_loses_its_buttons()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-telegram-" + Guid.NewGuid().ToString("N"));
        var handler = new RecordingHandler { RefuseDeleteOf = "11" };
        var door = new TelegramDoor(new HttpClient(handler), "token-test", "555", Path.Combine(directory, "telegram.chat"));

        await door.Retire([10, 11], CancellationToken.None);

        Assert.Equal(["deleteMessage 10", "deleteMessage 11", "editMessageText 11"], handler.Calls);
        var decoded = System.Net.WebUtility.UrlDecode(handler.Body);
        Assert.Contains("Запрос закрыт.", decoded);
        Assert.DoesNotContain("inline_keyboard", decoded);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }

        public string? Body { get; private set; }

        public List<string> Calls { get; } = [];

        public string? RefuseDeleteOf { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var method = request.RequestUri!.AbsolutePath.Split('/')[^1];
            var message = System.Text.RegularExpressions.Regex.Match(Body ?? "", "message_id=(\\d+)").Groups[1].Value;
            Calls.Add(message.Length > 0 ? method + " " + message : method);
            if (method == "deleteMessage" && message == RefuseDeleteOf)
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"ok":false}""") };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"ok":true,"result":{"message_id":321}}"""),
            };
        }
    }
}
