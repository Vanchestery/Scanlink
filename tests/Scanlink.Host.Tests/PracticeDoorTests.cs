namespace Scanlink.Host.Tests;

public class PracticeDoorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 22, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Invite_is_one_use_and_the_password_is_not_stored()
    {
        using var door = Open();
        var token = door.CreateInvite(Now);

        var created = door.AcceptInvite(token, "lera", "password-cabinet-9", Now);
        var again = door.AcceptInvite(token, "mira", "password-cabinet-9", Now);
        var reader = door.Authenticate("lera", "password-cabinet-9");
        var wrong = door.Authenticate("lera", "password-cabinet-8");

        Assert.Equal(InviteFault.None, created.Fault);
        Assert.Equal(DoorRole.Reader, reader?.Role);
        Assert.Equal("reader", DoorAccounts.RoleName(DoorRole.Reader));
        Assert.Null(wrong);
        Assert.Equal(InviteFault.Invalid, again.Fault);
        Assert.DoesNotContain("password-cabinet-9", File.ReadAllText(door.Path));
    }

    [Fact]
    public void Expired_link_and_a_taken_login_do_not_open_a_second_account()
    {
        using var door = Open();
        var expired = door.CreateInvite(Now);
        var live = door.CreateInvite(Now);

        var tooLate = door.AcceptInvite(expired, "lera", "password-cabinet-9", Now.AddDays(7));
        var taken = door.AcceptInvite(live, "yan", "password-cabinet-9", Now);
        var shaped = door.AcceptInvite(live, "a b", "password-cabinet-9", Now);
        var shortPassword = door.AcceptInvite(live, "mira", "short", Now);
        var created = door.AcceptInvite(live, "мира", "password-cabinet-9", Now);

        Assert.Equal(InviteFault.Invalid, tooLate.Fault);
        Assert.Equal(InviteFault.Taken, taken.Fault);
        Assert.Equal(InviteFault.Shape, shaped.Fault);
        Assert.Equal(InviteFault.Short, shortPassword.Fault);
        Assert.Equal(InviteFault.None, created.Fault);
        Assert.Equal(DoorRole.Doctor, door.Authenticate("yan", "ear")?.Role);
        Assert.Equal(DoorRole.Reader, door.Authenticate("мира", "password-cabinet-9")?.Role);
        Assert.Null(door.Authenticate("lera", "password-cabinet-9"));
    }

    [Fact]
    public void A_reader_invite_still_opens_the_tape_without_a_signature()
    {
        using var door = Open();
        var token = door.CreateInvite(Now);

        var created = door.AcceptInvite(token, "lera", "password-cabinet-9", Now, "Клиника Сон");
        var reader = door.Authenticate("lera", "password-cabinet-9");

        Assert.Equal(InviteFault.None, created.Fault);
        Assert.Equal(DoorRole.Reader, reader?.Role);
        Assert.Equal("", reader?.Name);
    }

    [Fact]
    public void A_broken_file_does_not_block_the_door()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-practice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "practice.json");
        File.WriteAllText(path, "{");
        var store = PracticeStore.Open(path, iterations: 1_000);

        var token = store.CreateInvite(Now);

        Assert.False(File.Exists(path + ".tmp"));
        Assert.True(File.Exists(path + ".bad"));
        Assert.Equal(InviteFault.None, store.Accept(token, "lera", "password-cabinet-9", Now, false).Fault);
        Directory.Delete(directory, recursive: true);
    }

    private static Opened Open()
    {
        var directory = Path.Combine(Path.GetTempPath(), "scanlink-practice-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "practice.json");
        var seeds = DoorAccounts.FromEnvironment(name => name switch
        {
            DoorAccounts.DoctorLoginVariable => "yan",
            DoorAccounts.DoctorPasswordVariable => "ear",
            DoorAccounts.OperatorLoginVariable => "ivan",
            DoorAccounts.OperatorPasswordVariable => "site",
            _ => null,
        });
        return new Opened(path, new PracticeDoor(
            seeds,
            PracticeStore.Open(path, iterations: 1_000),
            StudyStore.Open(Path.Combine(directory, "studies"))));
    }

    private sealed class Opened(string path, PracticeDoor door) : IDisposable
    {
        public string Path { get; } = path;
        private readonly PracticeDoor door = door;

        public string CreateInvite(DateTimeOffset now) => door.CreateInvite(now);

        public InviteAcceptance AcceptInvite(string token, string login, string password, DateTimeOffset now, string name = "") =>
            door.AcceptInvite(token, login, password, now, name);

        public DoorAccount? Authenticate(string login, string password) => door.Authenticate(login, password);

        public void Dispose()
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (directory is not null && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
