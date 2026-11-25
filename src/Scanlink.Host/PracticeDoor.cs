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

    public StudyResult SubmitStudy(string clientLogin, string clientName, string fileName, Stream content, string note, DateTimeOffset now)
    {
        var account = store.Named(clientLogin);
        var senderName = account?.Role == DoorRole.Sender ? account.Name : "";
        var result = studies.Add(clientLogin, clientName, fileName, content, note, now, senderName);
        if (result.Fault == StudyFault.None && account?.Role == DoorRole.Client)
            store.RememberName(clientLogin, clientName, now);
        return result;
    }

    public DoorAccount? Named(string login) => store.Named(login);

    public IReadOnlyList<StudyCard> Studies(string login, DoorRole role) => studies.List(login, role);

    public (Stream Stream, string FileName)? OpenStudy(string id, string login, DoorRole role) =>
        studies.Open(id, login, role);

    public StudyFault Conclude(string id, string text, DateTimeOffset now) =>
        studies.Conclude(id, text, now);
}
