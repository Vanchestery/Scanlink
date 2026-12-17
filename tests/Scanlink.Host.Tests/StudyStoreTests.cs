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
    public void A_revised_conclusion_replaces_the_text_and_a_foreign_file_is_refused()
    {
        using var door = Open();
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var study = door.Submit("lena", "Лена", @"C:\secret\night.EDF", file, "");
        var again = door.Submit("lena", "Лена", "note.txt", new MemoryStream("x"u8.ToArray()), "");
        var renamed = door.Submit("lena", "Лена", "scan.edf", new MemoryStream("%PDF-1.7 report"u8.ToArray()), "");
        var sent = door.Conclude(study.Card!.Id, "Альфа сохранена.");
        var first = door.List("yan", DoorRole.Doctor)[0];
        var second = door.Conclude(study.Card.Id, "Другой текст.");
        var card = door.List("yan", DoorRole.Doctor)[0];

        Assert.Equal("night.EDF", study.Card.FileName);
        Assert.Equal(StudyFault.Type, again.Fault);
        Assert.Equal(StudyFault.Type, renamed.Fault);
        Assert.Single(door.List("yan", DoorRole.Doctor));
        Assert.Equal(StudyFault.None, sent);
        Assert.Equal(StudyFault.None, second);
        Assert.Equal("Другой текст.", card.Conclusion);
        Assert.Equal(first.ConcludedAt, card.ConcludedAt);
        Assert.Equal(first.ChargedRubles, card.ChargedRubles);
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

    [Fact]
    public void Report_shots_stay_on_the_study_in_the_order_they_were_made()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var study = door.Submit("lena", "Лена", "night.edf", file, "");
        var id = study.Card!.Id;
        var plain = door.AddShot(id, "hello"u8.ToArray());
        var made = new List<string>();
        for (var i = 0; i < 21; i++)
        {
            var pdf = "%PDF-1.4\n"u8.ToArray().Append((byte)i).ToArray();
            var added = door.AddShot(id, pdf);
            Assert.Equal(StudyFault.None, added.Fault);
            made.Add(added.ShotId);
        }

        Assert.Equal(StudyFault.Type, plain.Fault);
        Assert.Equal(made, door.Shots(id, DoorRole.Doctor));
        Assert.Null(door.Shots(id, DoorRole.Client));
        Assert.Equal(StudyFault.Missing, door.AddShot(id, "%PDF-1.4\n"u8.ToArray(), DoorRole.Client).Fault);
        var first = door.ReadShot(id, made[0], DoorRole.Doctor);
        Assert.NotNull(first);
        Assert.Equal((byte)'%', ReadAll(first!.Value.Stream)[0]);
        Assert.Null(door.ReadShot(id, made[0], DoorRole.Client));
        Assert.Equal(StudyFault.None, door.RemoveShot(id, made[3]));
        var left = door.Shots(id, DoorRole.Doctor);
        Assert.DoesNotContain(made[3], left!);
        Assert.Equal(made.Where(item => item != made[3]), left);
        var folder = Path.Combine(door.StudiesPath, id + ".shots");
        Assert.False(File.Exists(Path.Combine(folder, made[3] + ".pdf")));
        Assert.Equal(20, Directory.GetFiles(folder).Length);
        Assert.Equal(left, door.ShotsAgain(id));
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        stream.Dispose();
        return copy.ToArray();
    }

    [Fact]
    public void A_signed_conclusion_stays_on_the_server_until_it_is_released()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var study = door.Submit("lena", "Лена", "night.edf", file, "");
        var id = study.Card!.Id;
        var pdf = "%PDF-1.4\n"u8.ToArray();

        Assert.Equal(StudyFault.Missing, door.SaveSigned(id, pdf));
        Assert.Equal(StudyFault.None, door.SaveProtocol(id, pdf));
        Assert.Equal(StudyFault.None, door.SaveSigned(id, pdf));
        Assert.Null(door.ReadConclusion(id, "lena", DoorRole.Client));
        Assert.True(door.List("yan", DoorRole.Doctor)[0].NeedsRelease);
        Assert.False(door.List("lena", DoorRole.Client)[0].Delivered);

        Assert.Equal(StudyFault.None, door.Release(id));
        var doctor = door.List("yan", DoorRole.Doctor)[0];
        var owner = door.List("lena", DoorRole.Client)[0];
        Assert.True(doctor.Delivered);
        Assert.False(doctor.NeedsRelease);
        Assert.True(owner.AnswerFresh);
        var opened = door.ReadConclusion(id, "lena", DoorRole.Client);
        Assert.NotNull(opened);
        Assert.Equal("%PDF-1.4\n", System.Text.Encoding.ASCII.GetString(ReadAll(opened!.Value.Stream)));
        Assert.False(door.List("lena", DoorRole.Client)[0].AnswerFresh);
        Assert.Null(door.ReadConclusion(id, "mira", DoorRole.Client));
    }

    [Fact]
    public void Unsigned_protocol_and_signed_file_both_stay_open()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var id = door.Submit("lena", "Лена", "night.edf", file, "").Card!.Id;
        var protocol = "%PDF-1.4\nprotocol"u8.ToArray();
        var tape = "%PDF-1.4\ntape"u8.ToArray();
        var signed = "%PDF-1.4\nsigned"u8.ToArray();

        Assert.Equal(StudyFault.None, door.SaveProtocol(id, protocol));
        Assert.Equal(StudyFault.None, door.SaveTape(id, tape));
        Assert.Equal(StudyFault.None, door.SaveSigned(id, signed));
        Assert.Null(door.ReadProtocol(id, "lena", DoorRole.Client));
        Assert.Null(door.ReadSigned(id, "lena", DoorRole.Client));
        Assert.Null(door.ReadTape(id, "lena", DoorRole.Client));
        using (var doctorTape = door.ReadTape(id, "yan", DoorRole.Doctor)!.Value.Stream)
            Assert.True(doctorTape.Length > 0);
        using (var doctorSigned = door.ReadSigned(id, "yan", DoorRole.Doctor)!.Value.Stream)
            Assert.True(doctorSigned.Length > 0);

        Assert.Equal(StudyFault.None, door.ReleaseUnsigned(id));
        Assert.Equal("protocol", TextAfter(door.ReadProtocol(id, "lena", DoorRole.Client)));
        Assert.Equal("tape", TextAfter(door.ReadTape(id, "lena", DoorRole.Client)));
        Assert.Null(door.ReadSigned(id, "lena", DoorRole.Client));
        Assert.True(door.List("yan", DoorRole.Doctor)[0].NeedsRelease);

        Assert.Equal(StudyFault.None, door.Release(id));
        var owner = door.List("lena", DoorRole.Client)[0];
        Assert.True(owner.UnsignedSent);
        Assert.True(owner.SignedSent);
        Assert.True(owner.TapeReady);
        Assert.Equal("protocol", TextAfter(door.ReadProtocol(id, "lena", DoorRole.Client)));
        Assert.Equal("signed", TextAfter(door.ReadSigned(id, "lena", DoorRole.Client)));
        Assert.Equal("tape", TextAfter(door.ReadTape(id, "lena", DoorRole.Client)));
        Assert.True(File.Exists(Path.Combine(door.StudiesPath, id + ".protocol.pdf")));
        Assert.True(File.Exists(Path.Combine(door.StudiesPath, id + ".signed.pdf")));
        Assert.True(File.Exists(Path.Combine(door.StudiesPath, id + ".tape.pdf")));
    }

    [Fact]
    public void Papers_stay_as_uploaded_files_and_a_client_cannot_store_them()
    {
        using var door = Open();
        door.Register("Лена", "lena", "password-client-9");
        using var file = new MemoryStream("0       edf-bytes"u8.ToArray());
        var id = door.Submit("lena", "Лена", "night.edf", file, "").Card!.Id;
        var protocol = "%PDF-1.4\nprotocol"u8.ToArray();
        var tape = "%PDF-1.4\ntape"u8.ToArray();
        var signed = "%PDF-1.4\nsigned-by-hand"u8.ToArray();

        Assert.Equal(StudyFault.Missing, door.SaveProtocol(id, protocol, "lena", DoorRole.Client));
        Assert.Equal(StudyFault.Missing, door.SaveTape(id, tape, "lena", DoorRole.Client));
        Assert.Equal(StudyFault.Missing, door.SaveSigned(id, signed, "lena", DoorRole.Client));
        Assert.Equal(StudyFault.Type, door.SaveProtocol(id, "not-a-pdf"u8.ToArray(), "yan", DoorRole.Doctor));
        Assert.Equal(StudyFault.Type, door.SaveTape(id, "not-a-pdf"u8.ToArray(), "yan", DoorRole.Doctor));

        Assert.Equal(StudyFault.None, door.SaveProtocol(id, protocol, "yan", DoorRole.Doctor));
        Assert.Equal(StudyFault.None, door.SaveTape(id, tape, "yan", DoorRole.Doctor));
        Assert.Equal(StudyFault.None, door.SaveSigned(id, signed, "yan", DoorRole.Doctor));

        var storedProtocol = door.ReadProtocol(id, "yan", DoorRole.Doctor);
        var storedTape = door.ReadTape(id, "yan", DoorRole.Doctor);
        var storedSigned = door.ReadSigned(id, "yan", DoorRole.Doctor);
        Assert.Equal("Лена_Протокол ЭЭГ.pdf", storedProtocol!.Value.FileName);
        Assert.Equal("Лена_Лента ЭЭГ.pdf", storedTape!.Value.FileName);
        Assert.Equal("Лена_Подписанный.pdf", storedSigned!.Value.FileName);
        var signedBytes = ReadAll(storedSigned.Value.Stream);
        storedProtocol.Value.Stream.Dispose();
        storedTape.Value.Stream.Dispose();
        storedSigned.Value.Stream.Dispose();
        Assert.Equal(signed, signedBytes);
        Assert.Equal(tape, File.ReadAllBytes(Path.Combine(door.StudiesPath, id + ".tape.pdf")));
        Assert.Null(door.ReadTape(id, "lena", DoorRole.Client));
        Assert.Null(door.ReadSigned(id, "lena", DoorRole.Client));
    }

    private static string TextAfter((Stream Stream, string FileName)? opened)
    {
        Assert.NotNull(opened);
        var text = System.Text.Encoding.ASCII.GetString(ReadAll(opened!.Value.Stream));
        var cut = text.IndexOf('\n');
        return cut < 0 ? text : text[(cut + 1)..];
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

        public string StudiesPath => Path.Combine(directory, "studies");

        public (StudyFault Fault, string ShotId) AddShot(string id, byte[] pdf, DoorRole role = DoorRole.Doctor) =>
            door.AddShot(id, role == DoorRole.Doctor ? "yan" : "lena", role, pdf);

        public IReadOnlyList<string>? Shots(string id, DoorRole role) =>
            door.Shots(id, role == DoorRole.Doctor ? "yan" : "lena", role);

        public (Stream Stream, string ShotId)? ReadShot(string id, string shotId, DoorRole role) =>
            door.OpenShot(id, shotId, role == DoorRole.Doctor ? "yan" : "lena", role);

        public StudyFault RemoveShot(string id, string shotId) =>
            door.RemoveShot(id, shotId, "yan", DoorRole.Doctor);

        public IReadOnlyList<string>? ShotsAgain(string id) =>
            StudyStore.Open(StudiesPath).Shots(id, "yan", DoorRole.Doctor);

        public StudyFault Conclude(string id, string text) => door.Conclude(id, text, Now);

        public StudyFault SaveProtocol(string id, byte[] pdf) => door.SaveProtocol(id, "yan", DoorRole.Doctor, pdf);

        public StudyFault SaveProtocol(string id, byte[] pdf, string login, DoorRole role) =>
            door.SaveProtocol(id, login, role, pdf);

        public StudyFault SaveTape(string id, byte[] pdf) => door.SaveTape(id, "yan", DoorRole.Doctor, pdf);

        public StudyFault SaveTape(string id, byte[] pdf, string login, DoorRole role) =>
            door.SaveTape(id, login, role, pdf);

        public StudyFault SaveSigned(string id, byte[] pdf) => door.SaveSigned(id, "yan", DoorRole.Doctor, pdf);

        public StudyFault SaveSigned(string id, byte[] pdf, string login, DoorRole role) =>
            door.SaveSigned(id, login, role, pdf);

        public StudyFault Release(string id) => door.ReleaseConclusion(id, "yan", DoorRole.Doctor);

        public StudyFault ReleaseUnsigned(string id) => door.ReleaseUnsigned(id, "yan", DoorRole.Doctor);

        public (Stream Stream, string FileName)? ReadProtocol(string id, string login, DoorRole role) =>
            door.OpenProtocol(id, login, role);

        public (Stream Stream, string FileName)? ReadSigned(string id, string login, DoorRole role) =>
            door.OpenSigned(id, login, role);

        public (Stream Stream, string FileName)? ReadTape(string id, string login, DoorRole role) =>
            door.OpenTape(id, login, role);

        public (Stream Stream, string FileName)? ReadConclusion(string id, string login, DoorRole role) =>
            door.OpenConclusion(id, login, role);

        public void Dispose()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
