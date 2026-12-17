using Scanlink.Edf;

namespace Scanlink.Host;

/// <summary>
/// Дверь практики: две учётки из окружения и приглашённые врачи из файла.
/// Приглашает только исходная запись врача. Приглашённый читает ленту и ссылок не создаёт.
/// </summary>
public sealed class PracticeDoor
{
    private readonly DoorAccounts seeds;
    private readonly PracticeStore store;
    private readonly StudyStore studies;

    public PracticeDoor(DoorAccounts seeds, PracticeStore store, StudyStore studies)
    {
        this.seeds = seeds;
        this.store = store;
        this.studies = studies;
    }

    public bool IsConfigured => seeds.IsConfigured;

    public DoorAccount? Authenticate(string login, string password)
    {
        if (seeds.HasLogin(login))
            return seeds.Authenticate(login, password);
        return store.Match(login, password);
    }

    public string CreateInvite(DateTimeOffset now, DoorRole role = DoorRole.Reader) => store.CreateInvite(now, role);

    public DoorRole? InviteRole(string token, DateTimeOffset now) => store.InviteRole(token, now);

    public InviteAcceptance AcceptInvite(string token, string login, string password, DateTimeOffset now, string name = "")
    {
        if (!seeds.IsConfigured)
            return new InviteAcceptance(InviteFault.Invalid, null);
        return store.Accept(token, login, password, now, seeds.HasLogin(login.Trim()), name);
    }

    public InviteAcceptance RegisterClient(string name, string login, string password, DateTimeOffset now)
    {
        if (!seeds.IsConfigured)
            return new InviteAcceptance(InviteFault.Invalid, null);
        return store.RegisterClient(name, login, password, now, seeds.HasLogin(login.Trim()));
    }

    public StudyResult SubmitStudy(
        string clientLogin,
        string clientName,
        string fileName,
        Stream content,
        string note,
        DateTimeOffset now,
        string sex,
        int ageYears,
        int? ageMonths,
        string diagnosis,
        bool forSelf = false)
    {
        var account = store.Named(clientLogin);
        var senderName = account?.Role == DoorRole.Sender ? account.Name : "";
        var result = studies.Add(clientLogin, clientName, fileName, content, note, now, senderName, sex, ageYears, ageMonths, diagnosis);
        if (result.Fault == StudyFault.None && result.Card is not null)
            Measure(result.Card.Id);
        if (forSelf && result.Fault == StudyFault.None && account?.Role == DoorRole.Client)
            store.RememberName(clientLogin, clientName, now);
        return result;
    }

    public string NoticeFor(string id, string login, string? comment)
    {
        Measure(id);
        var account = store.Named(login);
        var organization = account?.Role == DoorRole.Sender;
        var name = organization ? account!.Name : null;
        var facts = studies.Facts(id);
        int? quoted = organization && facts?.Minutes is int span ? store.PriceFor(login, span) : null;
        var seconds = facts?.Minutes is int minutes ? minutes * 60d : (double?)null;
        return StudyNotice.Compose(organization, name, seconds, facts?.Channels, comment, quoted);
    }

    public StudyFacts? Facts(string id)
    {
        Measure(id);
        return studies.Facts(id);
    }

    public TelegramButton[][]? WaitRows(string id)
    {
        var facts = studies.Facts(id);
        if (facts is null || facts.SenderName.Length > 0 || facts.AgreedRubles is not null)
            return null;
        return StudyReply.WaitRows(id);
    }

    public DoorAccount? Named(string login) => store.Named(login);

    public DoctorDeskLine DoctorDesk(string login) => store.DeskFor(login);

    public bool SaveDoctorProfile(string login, string name, string institution, string? logo, DateTimeOffset now) =>
        store.SaveDoctorFile(login, name, institution, logo, now);

    public string? CreateDoctorTemplate(string login, string name, string conclusion, DateTimeOffset now) =>
        store.CreateTemplate(login, name, conclusion, now);

    public string? UpdateDoctorTemplate(string login, string name, string conclusion, DateTimeOffset now) =>
        store.UpdateTemplate(login, name, conclusion, now);

    public IReadOnlyList<StudyCard> Studies(string login, DoorRole role)
    {
        if (role == DoorRole.Doctor)
        {
            foreach (var card in studies.List(login, role))
                Measure(card.Id);
        }

        var cards = studies.List(login, role);
        return role switch
        {
            DoorRole.Doctor => cards.Select(ForDoctor).ToArray(),
            DoorRole.Client => cards.Select(ForClient).ToArray(),
            DoorRole.Sender => cards.Select(ForSender).ToArray(),
            _ => [],
        };
    }

    public (Stream Stream, string FileName)? OpenStudy(string id, string login, DoorRole role) =>
        studies.Open(id, login, role);

    public IReadOnlyList<string>? Shots(string id, string login, DoorRole role) => studies.Shots(id, login, role);

    public (StudyFault Fault, string ShotId) AddShot(string id, string login, DoorRole role, ReadOnlySpan<byte> pdf) =>
        studies.AddShot(id, login, role, pdf);

    public (Stream Stream, string ShotId)? OpenShot(string id, string shotId, string login, DoorRole role) =>
        studies.OpenShot(id, shotId, login, role);

    public StudyFault RemoveShot(string id, string shotId, string login, DoorRole role) =>
        studies.RemoveShot(id, shotId, login, role);

    public StudyFault SaveProtocol(string id, string login, DoorRole role, ReadOnlySpan<byte> pdf) =>
        studies.SaveProtocol(id, login, role, pdf);

    public (Stream Stream, string FileName)? OpenProtocol(string id, string login, DoorRole role) =>
        studies.OpenProtocol(id, login, role);

    public StudyFault SaveTape(string id, string login, DoorRole role, ReadOnlySpan<byte> pdf) =>
        studies.SaveTape(id, login, role, pdf);

    public (Stream Stream, string FileName)? OpenTape(string id, string login, DoorRole role) =>
        studies.OpenTape(id, login, role);

    public (Stream Stream, string FileName)? OpenSigned(string id, string login, DoorRole role) =>
        studies.OpenSigned(id, login, role);

    public StudyFault SaveSigned(string id, string login, DoorRole role, ReadOnlySpan<byte> pdf) =>
        studies.SaveSigned(id, login, role, pdf);

    public StudyFault ReleaseConclusion(string id, string login, DoorRole role)
    {
        if (role != DoorRole.Doctor)
            return studies.ReleaseConclusion(id, login, role);

        Measure(id);
        var facts = studies.Facts(id);
        int? charge = null;
        if (facts is not null && facts.SenderName.Length > 0 && facts.ChargedRubles is null)
        {
            charge = facts.AgreedRubles ?? (facts.Minutes is int minutes ? store.PriceFor(facts.Owner, minutes) : null);
            if (charge is null)
                return StudyFault.Price;
        }

        return studies.ReleaseConclusion(id, login, role, charge);
    }

    public StudyFault ReleaseUnsigned(string id, string login, DoorRole role)
    {
        if (role != DoorRole.Doctor)
            return studies.ReleaseUnsigned(id, login, role);

        Measure(id);
        var facts = studies.Facts(id);
        int? charge = null;
        if (facts is not null && facts.SenderName.Length > 0 && facts.ChargedRubles is null)
        {
            charge = facts.AgreedRubles ?? (facts.Minutes is int minutes ? store.PriceFor(facts.Owner, minutes) : null);
            if (charge is null)
                return StudyFault.Price;
        }

        return studies.ReleaseUnsigned(id, login, role, charge);
    }

    public (Stream Stream, string FileName)? OpenConclusion(string id, string login, DoorRole role) =>
        studies.OpenConclusion(id, login, role);

    public StudyFault StartVideo(string id, string login, DoorRole role, string fileName, long total) =>
        role is DoorRole.Client or DoorRole.Sender ? studies.StartVideo(id, login, role, fileName, total) : StudyFault.Missing;

    public VideoProgress? Video(string id, string login, DoorRole role) => studies.Video(id, login, role);

    public void RememberTelegram(string id, long? message)
    {
        if (message is long value)
            studies.RememberTelegram(id, value);
    }

    public IReadOnlyList<long> TakeTelegram(string id) => studies.TakeTelegram(id);

    public (StudyFault Fault, VideoProgress Progress) AppendVideo(string id, string login, DoorRole role, long offset, ReadOnlySpan<byte> chunk) =>
        role is DoorRole.Client or DoorRole.Sender ? studies.AppendVideo(id, login, role, offset, chunk) : (StudyFault.Missing, default);

    public (Stream Stream, string ContentType)? OpenVideo(string id, string login, DoorRole role) => studies.OpenVideo(id, login, role);

    public StudyFault AcceptPrivate(string id, int rubles, int waitMinutes, DateTimeOffset now)
    {
        Measure(id);
        return studies.Accept(id, rubles, waitMinutes, now);
    }

    public StudyFault SetHandPrice(string id, int rubles)
    {
        if (rubles is < 1 or > 1_000_000)
            return StudyFault.Price;
        Measure(id);
        var facts = studies.Facts(id);
        if (facts is null || facts.SenderName.Length == 0)
            return StudyFault.Missing;
        if (facts.Concluded)
            return StudyFault.Closed;
        if (facts.Minutes is int minutes && store.PriceFor(facts.Owner, minutes) is not null)
            return StudyFault.Price;
        return studies.SetAgreed(id, rubles);
    }

    public StudyFault Conclude(string id, string text, DateTimeOffset now)
    {
        Measure(id);
        var facts = studies.Facts(id);
        if (facts is null)
            return StudyFault.Missing;
        int? charge = null;
        if (facts.SenderName.Length > 0)
        {
            charge = facts.AgreedRubles ?? (facts.Minutes is int minutes ? store.PriceFor(facts.Owner, minutes) : null);
            if (charge is null)
                return StudyFault.Price;
        }

        return studies.Conclude(id, text, now, charge);
    }

    public SiteDesk Desk(bool telegramToken, bool telegramChat, DateTimeOffset now)
    {
        var census = studies.Census();
        return new SiteDesk(
            census.Studies,
            census.Waiting,
            census.Concluded,
            census.PrivateStudies,
            census.OrganizationStudies,
            census.Bytes,
            telegramToken,
            telegramChat,
            store.Accounts(),
            store.Invites(now),
            Organizations());
    }

    public IReadOnlyList<AccountLine> Accounts() => store.Accounts();

    public IReadOnlyList<InviteLine> Invites(DateTimeOffset now) => store.Invites(now);

    public int RevokeInvites(DateTimeOffset now) => store.RevokeInvites(now);

    public bool RemoveAccount(string login, DateTimeOffset now) => store.RemoveAccount(login, now);

    public IReadOnlyList<OrganizationAccount> Organizations()
    {
        var list = new List<OrganizationAccount>();
        foreach (var sender in store.SenderPrices())
        {
            var debt = Math.Max(0, studies.ChargedTo(sender.Login) - sender.Repaid);
            list.Add(new OrganizationAccount(sender.Login, sender.Name, debt, sender.Routine, sender.Day, sender.Night, sender.Full, sender.Confirmed));
        }

        return list;
    }

    public int? Debt(string login)
    {
        var account = store.Named(login);
        if (account is null || account.Role != DoorRole.Sender)
            return null;
        var repaid = store.Repaid(login);
        return Math.Max(0, studies.ChargedTo(login) - repaid);
    }

    public StudyFault SetOrgPrices(string login, int routine, int day, int night, int full, DateTimeOffset now)
    {
        if (routine is < 1 or > 1_000_000
            || day is < 1 or > 1_000_000
            || night is < 1 or > 1_000_000
            || full is < 1 or > 1_000_000)
            return StudyFault.Price;
        return store.SetPrices(login, routine, day, night, full, now) ? StudyFault.None : StudyFault.Missing;
    }

    public StudyFault Repay(string login, int rubles, DateTimeOffset now)
    {
        if (rubles < 1)
            return StudyFault.Amount;
        var debt = Debt(login);
        if (debt is null)
            return StudyFault.Missing;
        if (rubles > debt)
            return StudyFault.Amount;
        return store.AddPayment(login, rubles, debt.Value - rubles, now) ? StudyFault.None : StudyFault.Missing;
    }

    public IReadOnlyList<PaymentNotice> FreshPayments(string login) => store.UnseenPayments(login);

    public bool MarkPaymentSeen(string login, int index) => store.MarkPaymentSeen(login, index);

    private void Measure(string id)
    {
        var facts = studies.Facts(id);
        if (facts is null || facts.Measured)
            return;

        int? minutes = null;
        int? channels = null;
        var opened = studies.Open(id, "", DoorRole.Doctor);
        if (opened is not null)
        {
            using (opened.Value.Stream)
            {
                try
                {
                    using var recording = EdfReader.Open(opened.Value.Stream);
                    minutes = StudyNotice.RoundedMinutes(recording.RecordedSpanSeconds);
                    channels = recording.Signals.Count(signal => !signal.IsAnnotation && signal.SampleRateHz is > 0);
                }
                catch (Exception exception) when (exception is EdfFormatException or ArgumentException or IOException)
                {
                }
            }
        }

        studies.Remember(id, minutes, channels, minutes is int span ? StudyNotice.Rubles(span) : null);
    }

    private StudyCard ForDoctor(StudyCard card)
    {
        if (card.SenderName.Length == 0 || card.AgreedRubles is not null)
            return card;
        var facts = studies.Facts(card.Id);
        var price = facts?.Minutes is int minutes && facts.Owner.Length > 0
            ? store.PriceFor(facts.Owner, minutes)
            : null;
        return card with { ListRubles = price };
    }

    private static StudyCard ForClient(StudyCard card) => card with
    {
        ListRubles = null,
        AgreedRubles = null,
        WaitMinutes = null,
        ChargedRubles = null,
    };

    private static StudyCard ForSender(StudyCard card) => card with
    {
        ListRubles = null,
        AgreedRubles = null,
        WaitMinutes = null,
        Reply = null,
    };
}
