namespace Scanlink.Host.Tests;

public class StudyStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 22, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_client_request_is_visible_to_the_doctor_and_not_to_another_client()
    {
        using var door = Open();
        var created = door.Register("Лена", "lena", "password-client-9");
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var study = door.Submit("lena", "Лена", "night.edf", file, "посмотрите ночную запись");

        var doctor = door.List("yan", DoorRole.Doctor);
        var owner = door.List("lena", DoorRole.Client);
        var other = door.List("mira", DoorRole.Client);
        var opened = door.Read(study.Card!.Id, "yan", DoorRole.Doctor);
        var denied = door.Read(study.Card.Id, "mira", DoorRole.Client);

        Assert.Equal(InviteFault.None, created.Fault);
        Assert.Equal(DoorRole.Client, door.Authenticate("lena", "password-client-9")?.Role);
        Assert.Equal("Лена", door.Authenticate("lena", "password-client-9")?.Name);
        Assert.Equal(StudyFault.None, study.Fault);
        Assert.Equal("Лена", doctor[0].ClientName);
        Assert.Equal("", doctor[0].SenderName);
        Assert.Equal("night.edf", owner[0].FileName);
        Assert.Empty(other);
        Assert.Equal("0       edf-bytes", System.Text.Encoding.UTF8.GetString(ReadAll(opened!.Value.Stream)));
        Assert.Null(denied);
        Assert.DoesNotContain("password-client-9", File.ReadAllText(door.AccountsPath));
    }

    [Fact]
    public void The_name_typed_for_oneself_replaces_the_registration_name()
    {
        using var door = Open();
        door.Register("UserTest", "lena", "password-client-9");
        using var empty = new MemoryStream("0       edf-bytes"u8.ToArray());
        var blank = door.Submit("lena", "   ", "night.edf", empty, "", forSelf: true);
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var study = door.Submit("lena", "Иванов Иван Иванович", "night.edf", file, "", forSelf: true);

        Assert.Equal(StudyFault.Name, blank.Fault);
        Assert.Equal("Иванов Иван Иванович", study.Card!.ClientName);
        Assert.Equal("Иванов Иван Иванович", door.Authenticate("lena", "password-client-9")?.Name);
        Assert.DoesNotContain(door.List("yan", DoorRole.Doctor), card => card.ClientName != "Иванов Иван Иванович");
    }

    [Fact]
    public void A_sending_clinic_keeps_its_name_and_the_patient_name_apart()
    {
        using var door = Open();
        var token = door.CreateSendingInvite(Now);
        var blank = door.AcceptSending(token, "clinic", "password-cabinet-9", "  ");
        var created = door.AcceptSending(token, "clinic", "password-cabinet-9", "Клиника Сон");
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var study = door.Submit("clinic", "Иванов Иван", "night.edf", file, "");
        var doctor = door.List("yan", DoorRole.Doctor);
        var own = door.List("clinic", DoorRole.Sender);
        var client = door.List("lena", DoorRole.Client);

        Assert.Equal(InviteFault.Name, blank.Fault);
        Assert.Equal(InviteFault.None, created.Fault);
        Assert.Equal(DoorRole.Sender, door.Authenticate("clinic", "password-cabinet-9")?.Role);
        Assert.Equal("Клиника Сон", door.Authenticate("clinic", "password-cabinet-9")?.Name);
        Assert.Equal("Иванов Иван", study.Card!.ClientName);
        Assert.Equal("Клиника Сон", study.Card.SenderName);
        Assert.Equal("Клиника Сон", doctor[0].SenderName);
        Assert.Equal("Иванов Иван", own[0].ClientName);
        Assert.Equal("Мужской", own[0].Sex);
        Assert.Equal(30, own[0].AgeYears);
        Assert.Empty(client);
        Assert.Null(door.Read(study.Card.Id, "lena", DoorRole.Client));
        Assert.DoesNotContain("password-cabinet-9", File.ReadAllText(door.AccountsPath));
    }

    [Fact]
    public void Conclusion_is_sent_once_and_a_foreign_file_is_refused()
    {
        using var door = Open();
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var study = door.Submit("lena", "Лена", @"C:\secret\night.EDF", file, "");
        var again = door.Submit("lena", "Лена", "note.txt", new MemoryStream("x"u8.ToArray()), "");
        var renamed = door.Submit("lena", "Лена", "scan.edf", new MemoryStream("%PDF-1.7 report"u8.ToArray()), "");
        var sent = door.Conclude(study.Card!.Id, "Альфа сохранена.");
        var second = door.Conclude(study.Card.Id, "Другой текст.");
        var card = door.List("yan", DoorRole.Doctor)[0];

        Assert.Equal("night.EDF", study.Card.FileName);
        Assert.Equal(StudyFault.Type, again.Fault);
        Assert.Equal(StudyFault.Type, renamed.Fault);
        Assert.Single(door.List("yan", DoorRole.Doctor));
        Assert.Equal(StudyFault.None, sent);
        Assert.Equal(StudyFault.Closed, second);
        Assert.Equal("Альфа сохранена.", card.Conclusion);
        Assert.Null(door.Read(study.Card.Id, "ivan", DoorRole.Operator));
    }

    [Fact]
    public void Sex_and_age_are_required_and_months_are_kept_only_under_two()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        using var missingSex = new MemoryStream("0       edf-bytes"u8.ToArray());
        var noSex = door.Submit("lena", "Лена", "night.edf", missingSex, "", sex: "");
        using var missingMonths = new MemoryStream("0       edf-bytes"u8.ToArray());
        var noMonths = door.Submit("lena", "Лена", "night.edf", missingMonths, "", ageYears: 1);
        using var badMonths = new MemoryStream("0       edf-bytes"u8.ToArray());
        var months = door.Submit("lena", "Лена", "night.edf", badMonths, "", ageYears: 0, ageMonths: 14);
        using var grown = new MemoryStream("0       edf-bytes"u8.ToArray());
        var adult = door.Submit("lena", "Лена", "night.edf", grown, "", ageYears: 34, ageMonths: 5, diagnosis: "  проверка  ");
        using var baby = new MemoryStream("0       edf-bytes"u8.ToArray());
        var child = door.Submit("lena", "Лена", "night.edf", baby, "", sex: "Женский", ageYears: 1, ageMonths: 3);
        var token = door.CreateSendingInvite(Now);
        door.AcceptSending(token, "clinic", "password-cabinet-9", "Клиника Сон");
        using var orgFile = new MemoryStream("0       edf-bytes"u8.ToArray());
        var org = door.Submit("clinic", "Лена", "night.edf", orgFile, "", ageYears: 0, ageMonths: 8);

        Assert.Equal(StudyFault.Sex, noSex.Fault);
        Assert.Equal(StudyFault.Age, noMonths.Fault);
        Assert.Equal(StudyFault.Age, months.Fault);
        Assert.Equal("Мужской", adult.Card!.Sex);
        Assert.Equal(34, adult.Card.AgeYears);
        Assert.Null(adult.Card.AgeMonths);
        Assert.Equal("проверка", adult.Card.Diagnosis);
        Assert.Equal("Женский", child.Card!.Sex);
        Assert.Equal(1, child.Card.AgeYears);
        Assert.Equal(3, child.Card.AgeMonths);
        Assert.Equal(0, org.Card!.AgeYears);
        Assert.Equal(8, org.Card.AgeMonths);
        Assert.Equal("", org.Card.Diagnosis);
        Assert.Equal(8, door.List("clinic", DoorRole.Sender)[0].AgeMonths);
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        stream.Dispose();
        return copy.ToArray();
    }

    private static Opened Open()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-studies-" + Guid.NewGuid().ToString("N"));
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
        return new Opened(directory, accounts, door);
    }

    private sealed class Opened(string directory, string accounts, PracticeDoor door) : IDisposable
    {
        public string AccountsPath { get; } = accounts;

        public InviteAcceptance Register(string name, string login, string password) =>
            door.RegisterClient(name, login, password, Now);

        public DoorAccount? Authenticate(string login, string password) => door.Authenticate(login, password);

        public StudyResult Submit(
            string login,
            string name,
            string fileName,
            Stream content,
            string note,
            string sex = "Мужской",
            int ageYears = 30,
            int? ageMonths = null,
            string diagnosis = "",
            bool forSelf = false) =>
            door.SubmitStudy(login, name, fileName, content, note, Now, sex, ageYears, ageMonths, diagnosis, forSelf);

        public string CreateSendingInvite(DateTimeOffset now) => door.CreateInvite(now, DoorRole.Sender);

        public InviteAcceptance AcceptSending(string token, string login, string password, string name) =>
            door.AcceptInvite(token, login, password, Now, name);

        public IReadOnlyList<StudyCard> List(string login, DoorRole role) => door.Studies(login, role);

        public (Stream Stream, string FileName)? Read(string id, string login, DoorRole role) =>
            door.OpenStudy(id, login, role);

        public StudyFault Conclude(string id, string text) => door.Conclude(id, text, Now);

        public void Dispose()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
