using System.Security.Cryptography;
using System.Text;

namespace Scanlink.Host;

public enum DoorRole
{
    Doctor,
    Operator,
    Reader,
    Client,
    Sender,
}

public sealed record DoorAccount(string Login, string Password, DoorRole Role, string Name = "");

/// <summary>
/// Две учётки двери. Пароли читаются из переменных окружения и в браузер не попадают.
/// Пока набор неполный или логины совпали, дверь считается ненастроенной.
/// </summary>
public sealed class DoorAccounts
{
    public const string DoctorLoginVariable = "SCANLINK_DOCTOR_LOGIN";
    public const string DoctorPasswordVariable = "SCANLINK_DOCTOR_PASSWORD";
    public const string OperatorLoginVariable = "SCANLINK_OPERATOR_LOGIN";
    public const string OperatorPasswordVariable = "SCANLINK_OPERATOR_PASSWORD";

    private readonly DoorAccount[] accounts;

    private DoorAccounts(DoorAccount[] accounts)
    {
        this.accounts = accounts;
    }

    public bool IsConfigured => accounts.Length == 2;

    public static string? ReadVariable(string variable)
    {
        var fromProcess = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(fromProcess))
            return fromProcess;
        if (!OperatingSystem.IsWindows())
            return null;
        return Environment.GetEnvironmentVariable(variable, EnvironmentVariableTarget.User);
    }

    public static DoorAccounts FromEnvironment(Func<string, string?> read)
    {
        var doctorLogin = Clean(read(DoctorLoginVariable));
        var doctorPassword = Clean(read(DoctorPasswordVariable));
        var operatorLogin = Clean(read(OperatorLoginVariable));
        var operatorPassword = Clean(read(OperatorPasswordVariable));
        if (doctorLogin is null || doctorPassword is null || operatorLogin is null || operatorPassword is null)
            return new DoorAccounts([]);
        if (doctorLogin.Equals(operatorLogin, StringComparison.Ordinal))
            return new DoorAccounts([]);

        return new DoorAccounts(
        [
            new DoorAccount(doctorLogin, doctorPassword, DoorRole.Doctor),
            new DoorAccount(operatorLogin, operatorPassword, DoorRole.Operator),
        ]);
    }

    public bool HasLogin(string login)
    {
        foreach (var account in accounts)
        {
            if (Same(account.Login, login))
                return true;
        }

        Same("scanlink", login);
        return false;
    }

    public DoorAccount? Authenticate(string login, string password)
    {
        DoorAccount? found = null;
        foreach (var account in accounts)
        {
            if (Same(account.Login, login))
                found = account;
        }

        if (found is null)
        {
            Same("scanlink", password);
            return null;
        }

        return Same(found.Password, password) ? found : null;
    }

    public static string RoleName(DoorRole role) => role switch
    {
        DoorRole.Doctor => "doctor",
        DoorRole.Operator => "operator",
        DoorRole.Client => "client",
        DoorRole.Sender => "sender",
        _ => "reader",
    };

    public static DoorRole? ParseRole(string? name) => name switch
    {
        "doctor" => DoorRole.Doctor,
        "operator" => DoorRole.Operator,
        "reader" => DoorRole.Reader,
        "client" => DoorRole.Client,
        "sender" => DoorRole.Sender,
        _ => null,
    };

    private static string? Clean(string? value)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static bool Same(string left, string right)
    {
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(left));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(right));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
