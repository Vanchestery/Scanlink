namespace Scanlink.Host.Tests;

public class DoorAccountsTests
{
    [Fact]
    public void Missing_password_leaves_the_door_unconfigured()
    {
        var door = DoorAccounts.FromEnvironment(name => name == DoorAccounts.DoctorPasswordVariable ? "  " : "value");

        Assert.False(door.IsConfigured);
        Assert.Null(door.Authenticate("value", "value"));
    }

    [Fact]
    public void Same_login_for_both_accounts_is_rejected()
    {
        var door = DoorAccounts.FromEnvironment(name => name.Contains("PASSWORD", StringComparison.Ordinal) ? "secret" : "same");

        Assert.False(door.IsConfigured);
    }

    [Fact]
    public void Doctor_and_operator_sign_in_as_themselves()
    {
        var door = DoorAccounts.FromEnvironment(name => name switch
        {
            DoorAccounts.DoctorLoginVariable => "yan",
            DoorAccounts.DoctorPasswordVariable => "ear",
            DoorAccounts.OperatorLoginVariable => "ivan",
            DoorAccounts.OperatorPasswordVariable => "site",
            _ => null,
        });

        var doctor = door.Authenticate("yan", "ear");
        var rejected = door.Authenticate("yan", "site");
        var unknown = door.Authenticate("guest", "ear");

        Assert.Equal(DoorRole.Doctor, doctor?.Role);
        Assert.Null(rejected);
        Assert.Null(unknown);
        Assert.Equal(DoorRole.Operator, door.Authenticate("ivan", "site")?.Role);
    }
}
