using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Scanlink.Host;

public enum InviteFault
{
    None,
    Invalid,
    Taken,
    Short,
    Shape,
    Name,
}

public sealed record InviteAcceptance(InviteFault Fault, string? Login);

public sealed record SenderPrice(string Login, string Name, int Routine, int Day, int Night, int Full, int Repaid, bool Confirmed = false);

public sealed record OrganizationAccount(string Login, string Name, int Debt, int Routine, int Day, int Night, int Full, bool Confirmed = false);

public sealed record AccountLine(string Login, string Name, string Role);

public sealed record InviteLine(string Role, DateTimeOffset Expires);

public sealed record SiteDesk(
    int Studies,
    int Waiting,
    int Concluded,
    int PrivateStudies,
    int OrganizationStudies,
    long Bytes,
    bool TelegramToken,
    bool TelegramChat,
    IReadOnlyList<AccountLine> Accounts,
    IReadOnlyList<InviteLine> Invites,
    IReadOnlyList<OrganizationAccount> Organizations);

/// <summary>
/// Приглашённые врачи и одноразовые ссылки. Пароль на диск пишется только как хеш.
/// Файл лежит вне репозитория.
/// </summary>
public sealed class PracticeStore
{
    public const int InviteDays = 7;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string path;
    private readonly int iterations;
    private readonly object gate = new();
    private readonly byte[] dummySalt = RandomNumberGenerator.GetBytes(16);
    private State state;

    private PracticeStore(string path, int iterations, State state)
    {
        this.path = path;
        this.iterations = iterations;
        this.state = state;
    }

    public static string DefaultPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "Scanlink", "practice.json");
    }

    public static PracticeStore Open(string path, int iterations = 100_000)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        return new PracticeStore(path, iterations, Load(path));
    }

    public DoorAccount? Match(string login, string password)
    {
        lock (gate)
        {
            var found = Find(login);
            if (found is null)
            {
                _ = HashPassword(password, dummySalt, iterations);
                return null;
            }

            var ok = PasswordMatches(password, found.Salt, found.Hash, found.Iterations);
            return ok ? new DoorAccount(found.Login, "", found.Role, found.Name) : null;
        }
    }

    public string CreateInvite(DateTimeOffset now, DoorRole role = DoorRole.Reader)
    {
        var token = ToBase64Url(RandomNumberGenerator.GetBytes(32));
        var kind = role == DoorRole.Sender ? DoorRole.Sender : DoorRole.Reader;
        lock (gate)
        {
            state.Invites.Add(new Invite
            {
                Hash = TokenHash(token),
                Expires = now.AddDays(InviteDays),
                Used = false,
                Role = kind,
            });
            Save(now);
        }

        return token;
    }

    public DoorRole? InviteRole(string token, DateTimeOffset now)
    {
        lock (gate)
        {
            var invite = FindInvite(token);
            if (invite is null || invite.Used || invite.Expires <= now)
                return null;
            return invite.Role == DoorRole.Sender ? DoorRole.Sender : DoorRole.Reader;
        }
    }

    public InviteAcceptance Accept(string token, string login, string password, DateTimeOffset now, bool seedOwnsLogin, string name = "")
    {
        var clean = login.Trim();
        var cleanName = name.Trim();
        if (!LoginOk(clean))
            return new InviteAcceptance(InviteFault.Shape, null);
        if (password.Length < 8 || password.Length > 128)
            return new InviteAcceptance(InviteFault.Short, null);

        lock (gate)
        {
            var invite = FindInvite(token);
            if (invite is null || invite.Used || invite.Expires <= now)
                return new InviteAcceptance(InviteFault.Invalid, null);
            if (invite.Role == DoorRole.Sender && !NameOk(cleanName))
                return new InviteAcceptance(InviteFault.Name, null);
            if (seedOwnsLogin || Find(clean) is not null)
                return new InviteAcceptance(InviteFault.Taken, null);

            var salt = RandomNumberGenerator.GetBytes(16);
            var sender = invite.Role == DoorRole.Sender;
            state.Readers.Add(new Reader
            {
                Login = clean,
                Name = sender ? cleanName : "",
                Salt = Convert.ToBase64String(salt),
                Hash = Convert.ToBase64String(HashPassword(password, salt, iterations)),
                Iterations = iterations,
                Role = sender ? DoorRole.Sender : DoorRole.Reader,
                Prices = sender ? new OrgPrices() : null,
            });
            invite.Used = true;
            Save(now);
            return new InviteAcceptance(InviteFault.None, clean);
        }
    }

    public InviteAcceptance RegisterClient(string name, string login, string password, DateTimeOffset now, bool seedOwnsLogin)
    {
        var cleanName = name.Trim();
        var clean = login.Trim();
        if (!NameOk(cleanName))
            return new InviteAcceptance(InviteFault.Name, null);
        if (!LoginOk(clean))
            return new InviteAcceptance(InviteFault.Shape, null);
        if (password.Length < 8 || password.Length > 128)
            return new InviteAcceptance(InviteFault.Short, null);

        lock (gate)
        {
            if (seedOwnsLogin || Find(clean) is not null)
                return new InviteAcceptance(InviteFault.Taken, null);

            var salt = RandomNumberGenerator.GetBytes(16);
            state.Readers.Add(new Reader
            {
                Login = clean,
                Name = cleanName,
                Salt = Convert.ToBase64String(salt),
                Hash = Convert.ToBase64String(HashPassword(password, salt, iterations)),
                Iterations = iterations,
                Role = DoorRole.Client,
            });
            Save(now);
            return new InviteAcceptance(InviteFault.None, clean);
        }
    }

    private Reader? Find(string login)
    {
        foreach (var reader in state.Readers)
        {
            if (reader.Login.Equals(login, StringComparison.Ordinal))
                return reader;
        }

        return null;
    }

    private Invite? FindInvite(string token)
    {
        var presented = Encoding.ASCII.GetBytes(TokenHash(token));
        Invite? found = null;
        foreach (var invite in state.Invites)
        {
            var stored = Encoding.ASCII.GetBytes(invite.Hash);
            if (stored.Length == presented.Length && CryptographicOperations.FixedTimeEquals(stored, presented))
                found = invite;
        }

        return found;
    }

    private void Save(DateTimeOffset now)
    {
        state.Invites.RemoveAll(invite => invite.Used || invite.Expires <= now);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, Json));
        File.Move(temp, path, overwrite: true);
    }

    private static State Load(string path)
    {
        if (!File.Exists(path))
            return new State();
        try
        {
            return JsonSerializer.Deserialize<State>(File.ReadAllText(path), Json) ?? new State();
        }
        catch (JsonException)
        {
            File.Move(path, path + ".bad", overwrite: true);
            return new State();
        }
    }

    public bool RememberName(string login, string name, DateTimeOffset now)
    {
        var clean = name.Trim();
        if (!NameOk(clean))
            return false;

        lock (gate)
        {
            var found = Find(login);
            if (found is null || found.Role != DoorRole.Client)
                return false;
            if (found.Name == clean)
                return true;
            found.Name = clean;
            Save(now);
            return true;
        }
    }

    public IReadOnlyList<SenderPrice> SenderPrices()
    {
        lock (gate)
        {
            var list = new List<SenderPrice>();
            foreach (var reader in state.Readers)
            {
                if (reader.Role != DoorRole.Sender)
                    continue;
                var prices = reader.Prices ?? new OrgPrices();
                var repaid = 0;
                foreach (var payment in reader.Payments ?? [])
                    repaid += payment.Rubles;
                list.Add(new SenderPrice(reader.Login, reader.Name, prices.Routine, prices.Day, prices.Night, prices.Full, repaid, prices.Confirmed));
            }

            return list;
        }
    }

    public int? PriceFor(string login, int minutes)
    {
        lock (gate)
        {
            var found = Find(login);
            if (found is null || found.Role != DoorRole.Sender)
                return null;
            var prices = found.Prices ?? new OrgPrices();
            return StudyNotice.Rubles(minutes, prices.Routine, prices.Day, prices.Night, prices.Full);
        }
    }

    public int Repaid(string login)
    {
        lock (gate)
        {
            var found = Find(login);
            if (found is null)
                return 0;
            var sum = 0;
            foreach (var payment in found.Payments ?? [])
                sum += payment.Rubles;
            return sum;
        }
    }

    public bool SetPrices(string login, int routine, int day, int night, int full, DateTimeOffset now)
    {
        lock (gate)
        {
            var found = Find(login);
            if (found is null || found.Role != DoorRole.Sender)
                return false;
            found.Prices = new OrgPrices
            {
                Routine = routine,
                Day = day,
                Night = night,
                Full = full,
                Confirmed = true,
            };
            Save(now);
            return true;
        }
    }

    public bool AddPayment(string login, int rubles, DateTimeOffset now)
    {
        lock (gate)
        {
            var found = Find(login);
            if (found is null || found.Role != DoorRole.Sender)
                return false;
            found.Payments ??= [];
            found.Payments.Add(new Payment { Rubles = rubles, At = now });
            Save(now);
            return true;
        }
    }

    public IReadOnlyList<AccountLine> Accounts()
    {
        lock (gate)
        {
            return state.Readers
                .OrderBy(reader => reader.Login, StringComparer.Ordinal)
                .Select(reader => new AccountLine(reader.Login, reader.Name, DoorAccounts.RoleName(reader.Role)))
                .ToArray();
        }
    }

    public IReadOnlyList<InviteLine> Invites(DateTimeOffset now)
    {
        lock (gate)
        {
            return state.Invites
                .Where(invite => !invite.Used && invite.Expires > now)
                .OrderBy(invite => invite.Expires)
                .Select(invite => new InviteLine(DoorAccounts.RoleName(invite.Role), invite.Expires))
                .ToArray();
        }
    }

    public int RevokeInvites(DateTimeOffset now)
    {
        lock (gate)
        {
            var open = state.Invites.Count(invite => !invite.Used && invite.Expires > now);
            if (open == 0)
                return 0;
            state.Invites.RemoveAll(invite => !invite.Used && invite.Expires > now);
            Save(now);
            return open;
        }
    }

    public bool RemoveAccount(string login, DateTimeOffset now)
    {
        var clean = login.Trim();
        if (!LoginOk(clean))
            return false;

        lock (gate)
        {
            var found = Find(clean);
            if (found is null)
                return false;
            state.Readers.Remove(found);
            Save(now);
            return true;
        }
    }

    public DoorAccount? Named(string login)
    {
        lock (gate)
        {
            var found = Find(login);
            return found is null ? null : new DoorAccount(found.Login, "", found.Role, found.Name);
        }
    }

    internal static bool NameOk(string name)
    {
        if (name.Length is < 1 or > 80)
            return false;
        foreach (var letter in name)
        {
            if (char.IsLetterOrDigit(letter) || letter is ' ' or '-' or '.')
                continue;
            return false;
        }

        return true;
    }

    private static bool LoginOk(string login)
    {
        if (login.Length < 3 || login.Length > 32)
            return false;
        foreach (var letter in login)
        {
            if (char.IsLetterOrDigit(letter) || letter is '.' or '_' or '-')
                continue;
            return false;
        }

        return true;
    }

    private static byte[] HashPassword(string password, byte[] salt, int rounds) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA256, 32);

    private static bool PasswordMatches(string password, string salt, string hash, int rounds)
    {
        byte[] saltBytes;
        byte[] expected;
        try
        {
            saltBytes = Convert.FromBase64String(salt);
            expected = Convert.FromBase64String(hash);
        }
        catch (FormatException)
        {
            return false;
        }

        var actual = HashPassword(password, saltBytes, rounds);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static string TokenHash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class State
    {
        public List<Reader> Readers { get; set; } = [];
        public List<Invite> Invites { get; set; } = [];
    }

    private sealed class Reader
    {
        public string Login { get; set; } = "";
        public string Name { get; set; } = "";
        public string Hash { get; set; } = "";
        public string Salt { get; set; } = "";
        public int Iterations { get; set; }
        public DoorRole Role { get; set; } = DoorRole.Reader;
        public OrgPrices? Prices { get; set; }
        public List<Payment> Payments { get; set; } = [];
    }

    private sealed class OrgPrices
    {
        public int Routine { get; set; } = 500;
        public int Day { get; set; } = 2500;
        public int Night { get; set; } = 4000;
        public int Full { get; set; } = 8000;
        public bool Confirmed { get; set; }
    }

    private sealed class Payment
    {
        public int Rubles { get; set; }
        public DateTimeOffset At { get; set; }
    }

    private sealed class Invite
    {
        public string Hash { get; set; } = "";
        public DateTimeOffset Expires { get; set; }
        public bool Used { get; set; }
        public DoorRole Role { get; set; } = DoorRole.Reader;
    }
}
