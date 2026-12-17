using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Scanlink.Web;

namespace Scanlink.Host.Tests;

public class BalanceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_private_hour_is_confirmed_from_the_list_and_hidden_until_then()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        var study = door.Submit("lena", "Лена", "twenty.edf", Tape(20 * 60));
        var id = study.Card!.Id;
        var before = door.List("lena", DoorRole.Client)[0];
        var accepted = door.Accept(id, 700, 60);
        var again = door.Accept(id, 500, 120);
        var seen = door.List("lena", DoorRole.Client)[0];
        var doctor = door.List("yan", DoorRole.Doctor)[0];

        Assert.Null(before.Reply);
        Assert.Null(before.ListRubles);
        Assert.Equal(StudyFault.None, accepted);
        Assert.Equal(StudyFault.Closed, again);
        Assert.Contains("около часа", seen.Reply);
        Assert.Contains("700 ₽", seen.Reply);
        Assert.DoesNotContain("Лена", seen.Reply);
        Assert.Equal(500, doctor.ListRubles);
        Assert.Equal(700, doctor.AgreedRubles);
        Assert.Equal("20 мин, 1 кан.", doctor.Reading);
    }

    [Fact]
    public void Hours_typed_after_the_other_button_set_the_price_outside_the_list()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        var study = door.Submit("lena", "Лена", "short.edf", Tape(8 * 60));
        var desk = new YanDesk();
        var ask = desk.OnCallback("a:" + study.Card!.Id + ":x", door.Door, Now);
        var hours = desk.OnText("4", door.Door, Now);
        var money = desk.OnText("700", door.Door, Now);
        var seen = door.List("lena", DoorRole.Client)[0];

        Assert.Equal("Напишите число часов, например 4.", ask!.Text);
        Assert.Equal("Напишите стоимость в рублях.", hours!.Text);
        Assert.Equal("Записано: около 4 часов, 700 ₽.", money!.Text);
        Assert.Contains("около 4 часов", seen.Reply);
        Assert.Contains("700 ₽", seen.Reply);
        Assert.Equal(study.Card.Id, ask.Study);
        Assert.False(ask.Closed);
        Assert.Equal(study.Card.Id, hours.Study);
        Assert.False(hours.Closed);
        Assert.Equal(study.Card.Id, money.Study);
        Assert.True(money.Closed);
    }

    [Fact]
    public void Telegram_messages_of_a_request_are_handed_out_once()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        var study = door.Submit("lena", "Лена", "short.edf", Tape(8 * 60));
        door.Door.RememberTelegram(study.Card!.Id, 10);
        door.Door.RememberTelegram(study.Card.Id, 12);
        door.Door.RememberTelegram(study.Card.Id, 10);
        door.Door.RememberTelegram(study.Card.Id, null);

        Assert.Equal([10L, 12L], door.Door.TakeTelegram(study.Card.Id));
        Assert.Empty(door.Door.TakeTelegram(study.Card.Id));
    }

    [Fact]
    public void The_hour_button_confirms_a_listed_private_study()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        var study = door.Submit("lena", "Лена", "twenty.edf", Tape(20 * 60));
        var desk = new YanDesk();
        var reply = desk.OnCallback("a:" + study.Card!.Id + ":60", door.Door, Now);
        var repeat = desk.OnCallback("a:" + study.Card.Id + ":30", door.Door, Now);

        Assert.Equal("Записано: около часа, 500 ₽.", reply!.Text);
        Assert.Equal("Срок уже записан.", repeat!.Text);
        Assert.Null(door.WaitRows(study.Card.Id));
    }

    [Fact]
    public void An_organization_is_charged_from_its_card_when_the_conclusion_goes_out()
    {
        using var door = Open();
        var token = door.CreateSendingInvite();
        door.AcceptSending(token, "clinic", "password-cabinet-9", "Клиника Сон");
        Assert.False(door.Organizations()[0].Confirmed);
        var saved = door.SetPrices("clinic", 300, 2500, 4000, 8000);
        var study = door.Submit("clinic", "Иванов Иван", "twenty.edf", Tape(20 * 60));
        var notice = door.Notice("clinic", study.Card!.Id, null);
        var outside = door.Submit("clinic", "Иванов Иван", "short.edf", Tape(8 * 60));
        var blocked = door.Conclude(outside.Card!.Id, "Короткое.");
        var notOnTheCard = door.SetHand(study.Card.Id, 50);
        var handwritten = door.SetHand(outside.Card.Id, 700);
        var shortSent = door.Conclude(outside.Card.Id, "Короткое.");
        var sent = door.Conclude(study.Card.Id, "Альфа сохранена.");
        var revised = door.Conclude(study.Card.Id, "Альфа сохранена. Второе предложение.");
        var owed = door.Organizations();
        var after = door.SetPrices("clinic", 900, 2500, 4000, 8000);
        var repaid = door.Repay("clinic", 100);
        var tooMuch = door.Repay("clinic", 901);
        var own = door.List("clinic", DoorRole.Sender);

        Assert.Equal(StudyFault.None, saved);
        Assert.Contains("По прайсу 300 ₽.", notice);
        Assert.DoesNotContain("500", notice);
        Assert.Equal(StudyFault.Price, blocked);
        Assert.Equal(StudyFault.Price, notOnTheCard);
        Assert.Equal(StudyFault.None, handwritten);
        Assert.Equal(StudyFault.None, shortSent);
        Assert.Equal(StudyFault.None, sent);
        Assert.Equal(StudyFault.None, revised);
        Assert.Equal(StudyFault.None, after);
        Assert.Equal("Клиника Сон", owed[0].Name);
        Assert.Equal(300, owed[0].Routine);
        Assert.True(owed[0].Confirmed);
        Assert.Equal(1000, owed[0].Debt);
        Assert.Equal(StudyFault.None, repaid);
        Assert.Equal(StudyFault.Amount, tooMuch);
        Assert.Equal(900, door.Organizations()[0].Debt);
        Assert.Equal(300, own.Single(card => card.Id == study.Card.Id).ChargedRubles);
        Assert.Equal("Альфа сохранена. Второе предложение.", own.Single(card => card.Id == study.Card.Id).Conclusion);
        Assert.Null(own[0].Reply);
    }

    [Fact]
    public void Releasing_an_outside_price_study_charges_the_agreed_sum()
    {
        using var door = Open();
        var token = door.CreateSendingInvite();
        door.AcceptSending(token, "clinic", "password-cabinet-9", "Клиника Сон");
        door.SetPrices("clinic", 300, 2500, 4000, 8000);
        var outside = door.Submit("clinic", "Седой Иван", "short.edf", Tape(8 * 60));
        var id = outside.Card!.Id;
        var pdf = "%PDF-1.4\n"u8.ToArray();

        Assert.Equal(StudyFault.Price, door.Door.ReleaseConclusion(id, "yan", DoorRole.Doctor));
        Assert.Equal(0, door.Organizations()[0].Debt);
        Assert.Equal(StudyFault.None, door.SetHand(id, 900));
        Assert.Equal(StudyFault.None, door.Door.SaveProtocol(id, "yan", DoorRole.Doctor, pdf));
        Assert.Equal(StudyFault.None, door.Door.SaveSigned(id, "yan", DoorRole.Doctor, pdf));
        Assert.Equal(StudyFault.None, door.Door.ReleaseConclusion(id, "yan", DoorRole.Doctor));
        Assert.Equal(900, door.Organizations()[0].Debt);
        Assert.Equal(900, door.List("clinic", DoorRole.Sender).Single().ChargedRubles);

        var conclusion = door.Door.OpenConclusion(id, "clinic", DoorRole.Sender);
        var protocol = door.Door.OpenProtocol(id, "yan", DoorRole.Doctor);
        Assert.Equal("Седой_2026-11-21_Протокол ЭЭГ.pdf", conclusion!.Value.FileName);
        Assert.Equal("Седой_2026-11-21_Протокол ЭЭГ.pdf", protocol!.Value.FileName);
        conclusion.Value.Stream.Dispose();
        protocol.Value.Stream.Dispose();

        Assert.Equal(StudyFault.None, door.Conclude(id, "Короткое."));
        Assert.Equal(900, door.Organizations()[0].Debt);
    }

    [Fact]
    public void Releasing_a_study_on_the_card_charges_the_card_price()
    {
        using var door = Open();
        var token = door.CreateSendingInvite();
        door.AcceptSending(token, "clinic", "password-cabinet-9", "Клиника Сон");
        door.SetPrices("clinic", 300, 2500, 4000, 8000);
        var study = door.Submit("clinic", "Иванов Иван", "twenty.edf", Tape(20 * 60));
        var id = study.Card!.Id;
        var pdf = "%PDF-1.4\n"u8.ToArray();
        Assert.Equal(StudyFault.None, door.Door.SaveProtocol(id, "yan", DoorRole.Doctor, pdf));
        Assert.Equal(StudyFault.None, door.Door.SaveSigned(id, "yan", DoorRole.Doctor, pdf));
        Assert.Equal(StudyFault.None, door.Door.ReleaseConclusion(id, "yan", DoorRole.Doctor));
        Assert.Equal(300, door.Organizations()[0].Debt);
    }

    [Fact]
    public void Releasing_without_a_signature_sends_the_protocol()
    {
        using var door = Open();
        var token = door.CreateSendingInvite();
        door.AcceptSending(token, "clinic", "password-cabinet-9", "Клиника Сон");
        door.SetPrices("clinic", 300, 2500, 4000, 8000);
        var study = door.Submit("clinic", "Иванов Иван", "twenty.edf", Tape(20 * 60));
        var id = study.Card!.Id;
        var protocol = "%PDF-1.4 unsigned\n"u8.ToArray();
        var signed = "%PDF-1.4 signed\n"u8.ToArray();

        Assert.Equal(StudyFault.Missing, door.Door.ReleaseUnsigned(id, "yan", DoorRole.Doctor));
        Assert.Equal(StudyFault.None, door.Door.SaveProtocol(id, "yan", DoorRole.Doctor, protocol));
        Assert.Equal(StudyFault.None, door.Door.ReleaseUnsigned(id, "yan", DoorRole.Doctor));

        var sent = door.List("clinic", DoorRole.Sender).Single();
        Assert.True(sent.Delivered);
        Assert.True(sent.Unsigned);
        Assert.False(sent.SignedReady);
        Assert.Equal(300, sent.ChargedRubles);
        using (var conclusion = door.Door.OpenConclusion(id, "clinic", DoorRole.Sender)!.Value.Stream)
        {
            var body = new byte[protocol.Length];
            Assert.Equal(protocol.Length, conclusion.Read(body));
            Assert.Equal(protocol, body);
        }

        Assert.Equal(StudyFault.None, door.Door.SaveSigned(id, "yan", DoorRole.Doctor, signed));
        Assert.Equal(StudyFault.None, door.Door.ReleaseConclusion(id, "yan", DoorRole.Doctor));
        var replaced = door.List("clinic", DoorRole.Sender).Single();
        Assert.True(replaced.Delivered);
        Assert.False(replaced.Unsigned);
        Assert.True(replaced.SignedReady);
        Assert.Equal(300, door.Organizations()[0].Debt);
    }

    [Fact]
    public void A_sent_study_with_a_stored_price_and_no_charge_is_charged_once()
    {
        var door = Open();
        var root = door.Root;
        try
        {
            var token = door.CreateSendingInvite();
            door.AcceptSending(token, "clinic", "password-cabinet-9", "Клиника Сон");
            var study = door.Submit("clinic", "Седой Иван", "short.edf", Tape(8 * 60));
            Assert.Equal(StudyFault.None, door.SetHand(study.Card!.Id, 900));
            Assert.Equal(0, door.Organizations()[0].Debt);

            var path = Path.Combine(root, "studies", "studies.json");
            var node = JsonNode.Parse(File.ReadAllText(path))!;
            node["items"]![0]!["deliveredAt"] = "2026-12-17T05:00:00+00:00";
            File.WriteAllText(path, node.ToJsonString());

            var again = OpenAt(root);
            Assert.Equal(900, again.Organizations()[0].Debt);
            var third = OpenAt(root);
            Assert.Equal(900, third.Organizations()[0].Debt);
        }
        finally
        {
            door.Dispose();
        }
    }

    [Fact]
    public void A_repayment_is_told_to_the_clinic_once_with_the_debt_left()
    {
        using var door = Open();
        var token = door.CreateSendingInvite();
        door.AcceptSending(token, "clinic", "password-cabinet-9", "Клиника Сон");
        door.SetPrices("clinic", 300, 2500, 4000, 8000);
        var study = door.Submit("clinic", "Седой Иван", "twenty.edf", Tape(20 * 60));
        Assert.Equal(StudyFault.None, door.Conclude(study.Card!.Id, "Альфа сохранена."));
        Assert.Equal(StudyFault.None, door.Repay("clinic", 100));
        Assert.Equal(StudyFault.None, door.Repay("clinic", 50));

        var fresh = door.Door.FreshPayments("clinic");
        Assert.Equal(2, fresh.Count);
        Assert.Equal((100, 200), (fresh[0].Rubles, fresh[0].DebtAfter));
        Assert.Equal((50, 150), (fresh[1].Rubles, fresh[1].DebtAfter));
        Assert.True(door.Door.MarkPaymentSeen("clinic", fresh[0].Index));
        var left = door.Door.FreshPayments("clinic");
        Assert.Single(left);
        Assert.Equal((50, 150), (left[0].Rubles, left[0].DebtAfter));
        Assert.True(door.Door.MarkPaymentSeen("clinic", left[0].Index));
        Assert.Empty(door.Door.FreshPayments("clinic"));
    }

    [Fact]
    public void The_download_header_keeps_underscores_in_the_utf8_name()
    {
        var header = NamedDownload.Attachment("Седой_2026-11-26_Протокол ЭЭГ.pdf");
        Assert.Equal(
            "attachment; filename*=UTF-8''%D0%A1%D0%B5%D0%B4%D0%BE%D0%B9_2026-11-26_%D0%9F%D1%80%D0%BE%D1%82%D0%BE%D0%BA%D0%BE%D0%BB%20%D0%AD%D0%AD%D0%93.pdf",
            header);
    }

    [Fact]
    public void A_protocol_file_uses_the_surname_and_the_exam_day()
    {
        var day = new DateTime(2026, 11, 26);
        Assert.Equal("Седой_2026-11-26_Протокол ЭЭГ.pdf", ProtocolNames.File("Седой", day));
        Assert.Equal("2026-11-26_Протокол ЭЭГ.pdf", ProtocolNames.File("   ", day));
        Assert.Equal("Седой_Протокол ЭЭГ.pdf", ProtocolNames.File("Седой", null));
        Assert.Equal("СедойИван_2026-11-26_Протокол ЭЭГ.pdf", ProtocolNames.File("Седой:Иван*", day));
        Assert.Equal("Протокол ЭЭГ.pdf", ProtocolNames.File(null, null));
    }

    private static byte[] Tape(double seconds)
    {
        var buffer = new byte[514];
        void Put(int at, string value, int width)
        {
            var bytes = Encoding.ASCII.GetBytes(value);
            for (var i = 0; i < width; i++)
                buffer[at + i] = i < bytes.Length ? bytes[i] : (byte)' ';
        }

        Put(0, "0", 8);
        Put(8, "X", 80);
        Put(88, "synthetic", 80);
        Put(168, "21.11.26", 8);
        Put(176, "02.40.00", 8);
        Put(184, "512", 8);
        Put(236, "1", 8);
        Put(244, seconds.ToString(CultureInfo.InvariantCulture), 8);
        Put(252, "1", 4);
        Put(256, "Fp1", 16);
        Put(360, "-100", 8);
        Put(368, "100", 8);
        Put(376, "-2048", 8);
        Put(384, "2047", 8);
        Put(472, "1", 8);
        return buffer;
    }

    private static Opened Open()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-balance-" + Guid.NewGuid().ToString("N"));
        return new Opened(directory, OpenAt(directory));
    }

    private static PracticeDoor OpenAt(string directory)
    {
        var accounts = Path.Combine(directory, "practice.json");
        var seeds = DoorAccounts.FromEnvironment(name => name switch
        {
            DoorAccounts.DoctorLoginVariable => "yan",
            DoorAccounts.DoctorPasswordVariable => "ear",
            DoorAccounts.OperatorLoginVariable => "ivan",
            DoorAccounts.OperatorPasswordVariable => "site",
            _ => null,
        });
        return new PracticeDoor(seeds, PracticeStore.Open(accounts, iterations: 1_000), StudyStore.Open(Path.Combine(directory, "studies")));
    }

    private sealed class Opened(string directory, PracticeDoor door) : IDisposable
    {
        public string Root { get; } = directory;

        public PracticeDoor Door { get; } = door;

        public InviteAcceptance Register(string name, string login, string password) =>
            door.RegisterClient(name, login, password, Now);

        public string CreateSendingInvite() => door.CreateInvite(Now, DoorRole.Sender);

        public InviteAcceptance AcceptSending(string token, string login, string password, string name) =>
            door.AcceptInvite(token, login, password, Now, name);

        public StudyResult Submit(string login, string name, string fileName, byte[] content) =>
            door.SubmitStudy(login, name, fileName, new MemoryStream(content), "", Now, "Мужской", 30, null, "");

        public IReadOnlyList<StudyCard> List(string login, DoorRole role) => door.Studies(login, role);

        public StudyFault Accept(string id, int rubles, int waitMinutes) =>
            door.AcceptPrivate(id, rubles, waitMinutes, Now);

        public StudyFault Conclude(string id, string text) => door.Conclude(id, text, Now);

        public StudyFault SetPrices(string login, int routine, int day, int night, int full) =>
            door.SetOrgPrices(login, routine, day, night, full, Now);

        public StudyFault SetHand(string id, int rubles) => door.SetHandPrice(id, rubles);

        public StudyFault Repay(string login, int rubles) => door.Repay(login, rubles, Now);

        public IReadOnlyList<OrganizationAccount> Organizations() => door.Organizations();

        public string Notice(string login, string id, string? comment) => door.NoticeFor(id, login, comment);

        public TelegramButton[][]? WaitRows(string id) => door.WaitRows(id);

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
