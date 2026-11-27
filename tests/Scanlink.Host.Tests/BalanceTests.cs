using System.Globalization;
using System.Text;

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
        Assert.Equal(StudyFault.None, after);
        Assert.Equal("Клиника Сон", owed[0].Name);
        Assert.Equal(300, owed[0].Routine);
        Assert.True(owed[0].Confirmed);
        Assert.Equal(1000, owed[0].Debt);
        Assert.Equal(StudyFault.None, repaid);
        Assert.Equal(StudyFault.Amount, tooMuch);
        Assert.Equal(900, door.Organizations()[0].Debt);
        Assert.Equal(300, own.Single(card => card.Id == study.Card.Id).ChargedRubles);
        Assert.Null(own[0].Reply);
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
        var accounts = Path.Combine(directory, "practice.json");
        var seeds = DoorAccounts.FromEnvironment(name => name switch
        {
            DoorAccounts.DoctorLoginVariable => "yan",
            DoorAccounts.DoctorPasswordVariable => "ear",
            DoorAccounts.OperatorLoginVariable => "ivan",
            DoorAccounts.OperatorPasswordVariable => "site",
            _ => null,
        });
        var door = new PracticeDoor(seeds, PracticeStore.Open(accounts, iterations: 1_000), StudyStore.Open(Path.Combine(directory, "studies")));
        return new Opened(directory, door);
    }

    private sealed class Opened(string directory, PracticeDoor door) : IDisposable
    {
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
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
