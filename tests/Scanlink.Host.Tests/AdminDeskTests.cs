namespace Scanlink.Host.Tests;

public class AdminDeskTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Removing_an_account_keeps_the_file_and_closes_the_login()
    {
        using var desk = Open();
        desk.Register("Лена", "lena", "password-client-9");
        using var file = new MemoryStream("edf-bytes"u8.ToArray());
        var study = desk.Submit("lena", "Лена", "night.edf", file);

        var before = desk.Door.Desk(true, false, Now);
        var removed = desk.Door.RemoveAccount("lena", Now);
        var after = desk.Door.Desk(true, false, Now);

        Assert.True(removed);
        Assert.Equal(1, before.Studies);
        Assert.Equal(1, before.PrivateStudies);
        Assert.Equal(0, before.Concluded);
        Assert.Contains(before.Accounts, account => account.Login == "lena" && account.Role == "client");
        Assert.DoesNotContain(after.Accounts, account => account.Login == "lena");
        Assert.Null(desk.Door.Authenticate("lena", "password-client-9"));
        Assert.Equal(1, after.Studies);
        Assert.Equal("edf-bytes".Length, after.Bytes);
        Assert.Equal("Лена", desk.Door.Studies("yan", DoorRole.Doctor)[0].ClientName);
        Assert.Equal(StudyFault.None, study.Fault);
        Assert.False(desk.Door.RemoveAccount("yan", Now));
    }

    [Fact]
    public void An_open_link_can_be_revoked_without_being_shown()
    {
        using var desk = Open();
        var token = desk.Door.CreateInvite(Now, DoorRole.Sender);
        var reader = desk.Door.CreateInvite(Now);

        var open = desk.Door.Invites(Now);
        var revoked = desk.Door.RevokeInvites(Now);

        Assert.Equal(2, open.Count);
        Assert.Contains(open, invite => invite.Role == "sender");
        Assert.Contains(open, invite => invite.Role == "reader");
        Assert.DoesNotContain(token, System.Text.Json.JsonSerializer.Serialize(open));
        Assert.DoesNotContain(reader, System.Text.Json.JsonSerializer.Serialize(open));
        Assert.Equal(2, revoked);
        Assert.Empty(desk.Door.Invites(Now));
        Assert.Null(desk.Door.InviteRole(token, Now));
        Assert.Null(desk.Door.InviteRole(reader, Now));
    }

    [Fact]
    public void The_census_counts_an_organization_apart_from_a_private_file()
    {
        using var desk = Open();
        var token = desk.Door.CreateInvite(Now, DoorRole.Sender);
        desk.Door.AcceptInvite(token, "clinic", "password-cabinet-9", Now, "Клиника Сон");
        using var clinicFile = new MemoryStream("clinic"u8.ToArray());
        desk.Submit("clinic", "Лена", "night.edf", clinicFile);
        desk.Register("Мира", "mira", "password-client-9");
        using var ownFile = new MemoryStream("own-file"u8.ToArray());
        desk.Submit("mira", "Мира", "day.edf", ownFile);

        var site = desk.Door.Desk(false, false, Now);

        Assert.Equal(2, site.Studies);
        Assert.Equal(1, site.OrganizationStudies);
        Assert.Equal(1, site.PrivateStudies);
        Assert.Equal(2, site.Waiting);
        Assert.Equal("clinic".Length + "own-file".Length, site.Bytes);
        Assert.False(site.TelegramToken);
        Assert.Contains(site.Organizations, org => org.Name == "Клиника Сон" && org.Debt == 0 && !org.Confirmed);
        Assert.DoesNotContain("Лена", site.Accounts.Select(account => account.Name));
    }

    private static Opened Open()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-admin-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "practice.json");
        var seeds = DoorAccounts.FromEnvironment(name => name switch
        {
            DoorAccounts.DoctorLoginVariable => "yan",
            DoorAccounts.DoctorPasswordVariable => "ear",
            DoorAccounts.OperatorLoginVariable => "ivan",
            DoorAccounts.OperatorPasswordVariable => "site",
            _ => null,
        });
        return new Opened(directory, new PracticeDoor(
            seeds,
            PracticeStore.Open(path, iterations: 1_000),
            StudyStore.Open(Path.Combine(directory, "studies"))));
    }

    private sealed class Opened(string directory, PracticeDoor door) : IDisposable
    {
        public PracticeDoor Door { get; } = door;

        public InviteAcceptance Register(string name, string login, string password) =>
            Door.RegisterClient(name, login, password, Now);

        public StudyResult Submit(string login, string name, string fileName, Stream file) =>
            Door.SubmitStudy(login, name, fileName, file, "", Now, "Женский", 30, null, "");

        public void Dispose()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
