using System.Text.Json;
using Scanlink.Web;

namespace Scanlink.Host;

public enum StudyFault
{
    None,
    Type,
    Size,
    Empty,
    Note,
    Name,
    Missing,
    Closed,
    Text,
    Price,
    Wait,
    Amount,
    Sex,
    Age,
    Diagnosis,
    Offset,
}

public readonly record struct VideoProgress(long Received, long Total, bool Done);

public sealed record StudyCard(
    string Id,
    string ClientName,
    string FileName,
    string Note,
    DateTimeOffset RequestedAt,
    string? Conclusion,
    DateTimeOffset? ConcludedAt,
    string SenderName = "",
    int? Minutes = null,
    int? Channels = null,
    int? ListRubles = null,
    int? AgreedRubles = null,
    int? WaitMinutes = null,
    int? ChargedRubles = null,
    string? Reply = null,
    string? Reading = null,
    string Sex = "",
    int? AgeYears = null,
    int? AgeMonths = null,
    string Diagnosis = "",
    string VideoName = "",
    bool VideoReady = false,
    bool ProtocolReady = false,
    bool SignedReady = false,
    bool Delivered = false,
    bool NeedsRelease = false,
    bool AnswerFresh = false,
    bool Unsigned = false,
    bool TapeReady = false,
    bool UnsignedSent = false,
    bool SignedSent = false);

public sealed record StudyFacts(
    string Id,
    string Owner,
    string SenderName,
    bool Measured,
    int? Minutes,
    int? Channels,
    int? ListRubles,
    int? AgreedRubles,
    int? WaitMinutes,
    int? ChargedRubles,
    bool Concluded);

public sealed record StudyResult(StudyFault Fault, StudyCard? Card);

public readonly record struct StudyCensus(
    int Studies,
    int Waiting,
    int Concluded,
    int PrivateStudies,
    int OrganizationStudies,
    long Bytes);

/// <summary>
/// Запросы клиентов. Файл лежит рядом с учётными записями, вне репозитория.
/// Имя из шапки EDF сюда не переносится.
/// </summary>
public sealed class StudyStore
{
    public const long MaxBytes = 256L * 1024 * 1024;
    public const long MaxVideoBytes = 16L * 1024 * 1024 * 1024;
    public const int VideoChunkBytes = 8 * 1024 * 1024;
    public const int MaxShots = 500;
    public const int MaxShotBytes = 32 * 1024 * 1024;

    private static readonly string[] VideoExtensions = [".mp4", ".webm", ".mov"];

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string directory;
    private readonly string indexPath;
    private readonly object gate = new();
    private State state;

    private StudyStore(string directory, State state)
    {
        this.directory = directory;
        indexPath = Path.Combine(directory, "studies.json");
        this.state = state;
    }

    public static StudyStore Open(string directory)
    {
        Directory.CreateDirectory(directory);
        var index = Path.Combine(directory, "studies.json");
        var store = new StudyStore(directory, Load(index));
        store.ChargeMarked();
        return store;
    }

    public StudyResult Add(
        string clientLogin,
        string clientName,
        string fileName,
        Stream content,
        string note,
        DateTimeOffset now,
        string senderName = "",
        string sex = "",
        int ageYears = -1,
        int? ageMonths = null,
        string diagnosis = "")
    {
        var cleanName = clientName.Trim();
        var cleanSender = senderName.Trim();
        if (!PracticeStore.NameOk(cleanName))
            return new StudyResult(StudyFault.Name, null);
        var cleanSex = sex.Trim();
        if (cleanSex is not "Мужской" and not "Женский")
            return new StudyResult(StudyFault.Sex, null);
        if (ageYears is < 0 or > 120)
            return new StudyResult(StudyFault.Age, null);
        int? cleanMonths = null;
        if (ageYears < 2)
        {
            if (ageMonths is not int months || months is < 0 or > 11)
                return new StudyResult(StudyFault.Age, null);
            cleanMonths = months;
        }

        var cleanDiagnosis = diagnosis.Trim();
        if (cleanDiagnosis.Length > 500)
            return new StudyResult(StudyFault.Diagnosis, null);
        var cleanNote = note.Trim();
        if (cleanNote.Length > 500)
            return new StudyResult(StudyFault.Note, null);
        var safeName = Path.GetFileName(fileName.Trim());
        var extension = Path.GetExtension(safeName);
        if (!extension.Equals(".edf", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".bdf", StringComparison.OrdinalIgnoreCase))
            return new StudyResult(StudyFault.Type, null);

        var id = Guid.NewGuid().ToString("N");
        var stored = id + extension.ToLowerInvariant();
        var full = Path.Combine(directory, stored);
        long total;
        try
        {
            total = CopyLimited(content, full);
        }
        catch (IOException)
        {
            TryDelete(full);
            throw;
        }

        if (total == 0)
        {
            TryDelete(full);
            return new StudyResult(StudyFault.Empty, null);
        }

        if (total < 0)
        {
            TryDelete(full);
            return new StudyResult(StudyFault.Size, null);
        }

        if (!StartsAsRecording(full))
        {
            TryDelete(full);
            return new StudyResult(StudyFault.Type, null);
        }

        var item = new Item
        {
            Id = id,
            ClientLogin = clientLogin,
            ClientName = cleanName,
            FileName = safeName,
            Stored = stored,
            Note = cleanNote,
            RequestedAt = now,
            SenderName = cleanSender,
            Sex = cleanSex,
            AgeYears = ageYears,
            AgeMonths = cleanMonths,
            Diagnosis = cleanDiagnosis,
        };

        lock (gate)
        {
            state.Items.Add(item);
            Save();
        }

        return new StudyResult(StudyFault.None, ToCard(item));
    }

    public IReadOnlyList<StudyCard> List(string login, DoorRole role)
    {
        lock (gate)
        {
            IEnumerable<Item> items = state.Items;
            if (role is DoorRole.Client or DoorRole.Sender)
                items = items.Where(item => item.ClientLogin.Equals(login, StringComparison.Ordinal));
            else if (role != DoorRole.Doctor)
                return [];

            return items
                .OrderByDescending(item => item.RequestedAt)
                .Select(ToCard)
                .ToArray();
        }
    }

    public StudyCensus Census()
    {
        lock (gate)
        {
            var concluded = 0;
            var organizations = 0;
            long bytes = 0;
            foreach (var item in state.Items)
            {
                if (item.Conclusion is not null)
                    concluded++;
                if (!string.IsNullOrWhiteSpace(item.SenderName))
                    organizations++;
                bytes += StoredBytes(item.Stored);
                if (item.VideoReady)
                    bytes += StoredBytes(item.VideoStored);
            }

            var studies = state.Items.Count;
            return new StudyCensus(studies, studies - concluded, concluded, studies - organizations, organizations, bytes);
        }
    }

    private long StoredBytes(string stored)
    {
        if (string.IsNullOrWhiteSpace(stored) || stored != Path.GetFileName(stored))
            return 0;
        var full = Path.Combine(directory, stored);
        return File.Exists(full) ? new FileInfo(full).Length : 0;
    }

    public (Stream Stream, string FileName)? Open(string id, string login, DoorRole role)
    {
        if (!IdOk(id))
            return null;

        Item? item;
        lock (gate)
            item = state.Items.FirstOrDefault(entry => entry.Id.Equals(id, StringComparison.Ordinal));
        if (item is null)
            return null;
        if (role is DoorRole.Client or DoorRole.Sender && !item.ClientLogin.Equals(login, StringComparison.Ordinal))
            return null;
        if (role is not DoorRole.Doctor and not DoorRole.Client and not DoorRole.Sender)
            return null;

        var full = Path.Combine(directory, item.Stored);
        if (!File.Exists(full))
            return null;
        return (File.OpenRead(full), item.FileName);
    }

    public IReadOnlyList<string>? Shots(string id, string login, DoorRole role)
    {
        if (role != DoorRole.Doctor)
            return null;
        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null)
                return null;
            item.Shots ??= [];
            return item.Shots.ToArray();
        }
    }

    public (StudyFault Fault, string ShotId) AddShot(string id, string login, DoorRole role, ReadOnlySpan<byte> pdf)
    {
        if (role != DoorRole.Doctor)
            return (StudyFault.Missing, "");
        if (pdf.Length == 0 || !LooksLikePdf(pdf))
            return (StudyFault.Type, "");
        if (pdf.Length > MaxShotBytes)
            return (StudyFault.Size, "");

        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null)
                return (StudyFault.Missing, "");
            item.Shots ??= [];
            if (item.Shots.Count >= MaxShots)
                return (StudyFault.Size, "");

            var shotId = Guid.NewGuid().ToString("N");
            var folder = Path.Combine(directory, item.Id + ".shots");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, shotId + ".pdf"), pdf);
            item.Shots.Add(shotId);
            Save();
            return (StudyFault.None, shotId);
        }
    }

    public (Stream Stream, string ShotId)? OpenShot(string id, string shotId, string login, DoorRole role)
    {
        if (role != DoorRole.Doctor || !IdOk(shotId))
            return null;

        string full;
        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item?.Shots is null || !item.Shots.Contains(shotId, StringComparer.Ordinal))
                return null;
            full = Path.Combine(directory, item.Id + ".shots", shotId + ".pdf");
        }

        if (!File.Exists(full))
            return null;
        return (File.OpenRead(full), shotId);
    }

    public StudyFault SaveProtocol(string id, string login, DoorRole role, ReadOnlySpan<byte> pdf)
    {
        if (role != DoorRole.Doctor)
            return StudyFault.Missing;
        if (pdf.Length == 0 || !LooksLikePdf(pdf))
            return StudyFault.Type;
        if (pdf.Length > MaxBytes)
            return StudyFault.Size;

        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null)
                return StudyFault.Missing;
            File.WriteAllBytes(ProtocolPath(item.Id), pdf);
            item.ProtocolReady = true;
            Save();
            return StudyFault.None;
        }
    }

    public (Stream Stream, string FileName)? OpenProtocol(string id, string login, DoorRole role) =>
        OpenPaper(id, login, role, item => item.ProtocolReady, item => role == DoorRole.Doctor || UnsignedSent(item), ProtocolPath, PaperName);

    public StudyFault SaveTape(string id, string login, DoorRole role, ReadOnlySpan<byte> pdf)
    {
        if (role != DoorRole.Doctor)
            return StudyFault.Missing;
        if (pdf.Length == 0 || !LooksLikePdf(pdf))
            return StudyFault.Type;
        if (pdf.Length > MaxBytes)
            return StudyFault.Size;

        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null)
                return StudyFault.Missing;
            File.WriteAllBytes(TapePath(item.Id), pdf);
            item.TapeReady = true;
            Save();
            return StudyFault.None;
        }
    }

    public (Stream Stream, string FileName)? OpenTape(string id, string login, DoorRole role) =>
        OpenPaper(id, login, role, item => item.TapeReady, item => role == DoorRole.Doctor || UnsignedSent(item) || SignedSent(item), TapePath, TapeName);

    public (Stream Stream, string FileName)? OpenSigned(string id, string login, DoorRole role) =>
        OpenPaper(id, login, role, item => item.SignedReady, item => role == DoorRole.Doctor || SignedSent(item), SignedPath, SignedName);

    public StudyFault SaveSigned(string id, string login, DoorRole role, ReadOnlySpan<byte> pdf)
    {
        if (role != DoorRole.Doctor)
            return StudyFault.Missing;
        if (pdf.Length == 0 || !LooksLikePdf(pdf))
            return StudyFault.Type;
        if (pdf.Length > MaxBytes)
            return StudyFault.Size;

        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null || !item.ProtocolReady)
                return StudyFault.Missing;
            File.WriteAllBytes(SignedPath(item.Id), pdf);
            item.SignedReady = true;
            item.SignedAt = DateTimeOffset.UtcNow;
            Save();
            return StudyFault.None;
        }
    }

    public StudyFault ReleaseConclusion(string id, string login, DoorRole role, int? charge = null)
    {
        if (role != DoorRole.Doctor)
            return StudyFault.Missing;

        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null || !item.SignedReady)
                return StudyFault.Missing;
            var signed = SignedPath(item.Id);
            if (!File.Exists(signed))
                return StudyFault.Missing;
            File.Copy(signed, ReleasedPath(item.Id), overwrite: true);
            item.DeliveredAt = DateTimeOffset.UtcNow;
            item.SignedReleased = true;
            item.Unsigned = false;
            item.AnswerSeen = false;
            if (charge is int rubles && item.ChargedRubles is null)
                item.ChargedRubles = rubles;
            Save();
            return StudyFault.None;
        }
    }

    public StudyFault ReleaseUnsigned(string id, string login, DoorRole role, int? charge = null)
    {
        if (role != DoorRole.Doctor)
            return StudyFault.Missing;

        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null || !item.ProtocolReady)
                return StudyFault.Missing;
            var protocol = ProtocolPath(item.Id);
            if (!File.Exists(protocol))
                return StudyFault.Missing;
            File.Copy(protocol, ReleasedPath(item.Id), overwrite: true);
            item.DeliveredAt = DateTimeOffset.UtcNow;
            item.UnsignedReleased = true;
            item.Unsigned = true;
            item.AnswerSeen = false;
            if (charge is int rubles && item.ChargedRubles is null)
                item.ChargedRubles = rubles;
            Save();
            return StudyFault.None;
        }
    }

    public (Stream Stream, string FileName)? OpenConclusion(string id, string login, DoorRole role)
    {
        if (role is not (DoorRole.Client or DoorRole.Sender) || !IdOk(id))
            return null;

        string full;
        string clientName;
        string stored;
        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item?.DeliveredAt is null)
                return null;
            full = ReleasedPath(item.Id);
            if (!File.Exists(full))
                return null;
            clientName = item.ClientName;
            stored = item.Stored;
            NoteSeen(item);
        }

        return (File.OpenRead(full), PaperName(clientName, stored));
    }

    private void ChargeMarked()
    {
        var changed = false;
        foreach (var item in state.Items)
        {
            if (item.DeliveredAt is null || item.ChargedRubles is not null || item.AgreedRubles is null)
                continue;
            if (item.SenderName.Length == 0)
                continue;
            item.ChargedRubles = item.AgreedRubles;
            changed = true;
        }

        if (changed)
            Save();
    }

    private string PaperName(string clientName, string stored) =>
        ProtocolNames.File(PatientPassport.Split(clientName).Surname, ExamStart(stored));

    private DateTime? ExamStart(string stored)
    {
        if (string.IsNullOrWhiteSpace(stored) || stored != Path.GetFileName(stored))
            return null;
        var full = Path.Combine(directory, stored);
        if (!File.Exists(full))
            return null;
        try
        {
            using var recording = Scanlink.Edf.EdfReader.Open(full);
            return recording.Start;
        }
        catch (Exception ex) when (ex is Scanlink.Edf.EdfFormatException or IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private (Stream Stream, string FileName)? OpenPaper(
        string id,
        string login,
        DoorRole role,
        Func<Item, bool> ready,
        Func<Item, bool> allowed,
        Func<string, string> path,
        Func<string, string, string> name)
    {
        string full;
        string fileName;
        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null || !ready(item) || !allowed(item))
                return null;
            full = path(item.Id);
            if (!File.Exists(full))
                return null;
            fileName = name(item.ClientName, item.Stored);
            if (role != DoorRole.Doctor)
                NoteSeen(item);
        }

        return (File.OpenRead(full), fileName);
    }

    private void NoteSeen(Item item)
    {
        if (item.AnswerSeen)
            return;
        item.AnswerSeen = true;
        Save();
    }

    private static bool UnsignedSent(Item item) =>
        item.UnsignedReleased || (item.Unsigned && item.DeliveredAt is not null);

    private static bool SignedSent(Item item) =>
        item.SignedReleased || (item.DeliveredAt is not null && !item.Unsigned && item.SignedReady);

    private string ProtocolPath(string id) => Path.Combine(directory, id + ".protocol.pdf");

    private string TapePath(string id) => Path.Combine(directory, id + ".tape.pdf");

    private string SignedPath(string id) => Path.Combine(directory, id + ".signed.pdf");

    private string ReleasedPath(string id) => Path.Combine(directory, id + ".released.pdf");

    private string TapeName(string clientName, string stored) =>
        ProtocolNames.Tape(PatientPassport.Split(clientName).Surname, ExamStart(stored));

    private string SignedName(string clientName, string stored) =>
        ProtocolNames.Signed(PatientPassport.Split(clientName).Surname, ExamStart(stored));

    public StudyFault RemoveShot(string id, string shotId, string login, DoorRole role)
    {
        if (role != DoorRole.Doctor || !IdOk(shotId))
            return StudyFault.Missing;

        string? full;
        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item?.Shots is null || !item.Shots.Remove(shotId))
                return StudyFault.Missing;
            full = Path.Combine(directory, item.Id + ".shots", shotId + ".pdf");
            Save();
        }

        TryDelete(full);
        return StudyFault.None;
    }

    public StudyFault StartVideo(string id, string login, DoorRole role, string fileName, long total)
    {
        var safeName = Path.GetFileName(fileName.Trim());
        var extension = Path.GetExtension(safeName).ToLowerInvariant();
        if (!VideoExtensions.Contains(extension))
            return StudyFault.Type;
        if (total <= 0)
            return StudyFault.Empty;
        if (total > MaxVideoBytes)
            return StudyFault.Size;

        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null)
                return StudyFault.Missing;
            if (item.VideoReady)
                return StudyFault.Closed;
            if (item.VideoName == safeName && item.VideoTotal == total)
                return StudyFault.None;

            if (item.VideoStored.Length > 0)
                TryDelete(Path.Combine(directory, item.VideoStored + ".part"));
            item.VideoName = safeName;
            item.VideoTotal = total;
            item.VideoStored = item.Id + ".video" + extension;
            Save();
            return StudyFault.None;
        }
    }

    public VideoProgress? Video(string id, string login, DoorRole role)
    {
        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null || item.VideoStored.Length == 0)
                return null;
            return new VideoProgress(item.VideoReady ? item.VideoTotal : PartBytes(item), item.VideoTotal, item.VideoReady);
        }
    }

    public (StudyFault Fault, VideoProgress Progress) AppendVideo(string id, string login, DoorRole role, long offset, ReadOnlySpan<byte> chunk)
    {
        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null || item.VideoStored.Length == 0)
                return (StudyFault.Missing, default);
            if (item.VideoReady)
                return (StudyFault.Closed, new VideoProgress(item.VideoTotal, item.VideoTotal, true));

            var part = Path.Combine(directory, item.VideoStored + ".part");
            var received = PartBytes(item);
            if (offset != received)
                return (StudyFault.Offset, new VideoProgress(received, item.VideoTotal, false));
            if (chunk.Length == 0 || chunk.Length > VideoChunkBytes || received + chunk.Length > item.VideoTotal)
                return (StudyFault.Size, new VideoProgress(received, item.VideoTotal, false));
            if (received == 0 && !LooksLikeVideo(chunk))
                return (StudyFault.Type, new VideoProgress(0, item.VideoTotal, false));

            using (var output = new FileStream(part, FileMode.Append, FileAccess.Write))
                output.Write(chunk);
            received += chunk.Length;
            if (received == item.VideoTotal)
            {
                File.Move(part, Path.Combine(directory, item.VideoStored), overwrite: true);
                item.VideoReady = true;
                Save();
            }

            return (StudyFault.None, new VideoProgress(received, item.VideoTotal, item.VideoReady));
        }
    }

    public (Stream Stream, string ContentType)? OpenVideo(string id, string login, DoorRole role)
    {
        string full;
        string extension;
        lock (gate)
        {
            var item = Owned(id, login, role);
            if (item is null || !item.VideoReady)
                return null;
            full = Path.Combine(directory, item.VideoStored);
            extension = Path.GetExtension(item.VideoStored);
        }

        if (!File.Exists(full))
            return null;
        var type = extension switch
        {
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            _ => "video/mp4",
        };
        return (File.OpenRead(full), type);
    }

    public void RememberTelegram(string id, long message)
    {
        lock (gate)
        {
            var item = IdOk(id) ? Find(id) : null;
            if (item is null || item.TelegramMessages.Contains(message))
                return;
            item.TelegramMessages.Add(message);
            Save();
        }
    }

    /// <summary>Отдаёт сообщения запроса в Телеграме и забывает их, чтобы убрать их из чата один раз.</summary>
    public IReadOnlyList<long> TakeTelegram(string id)
    {
        lock (gate)
        {
            var item = IdOk(id) ? Find(id) : null;
            if (item is null || item.TelegramMessages.Count == 0)
                return [];
            var taken = item.TelegramMessages.ToArray();
            item.TelegramMessages.Clear();
            Save();
            return taken;
        }
    }

    private Item? Owned(string id, string login, DoorRole role)
    {
        if (!IdOk(id))
            return null;
        var item = Find(id);
        if (item is null)
            return null;
        if (role == DoorRole.Doctor)
            return item;
        if (role is DoorRole.Client or DoorRole.Sender && item.ClientLogin.Equals(login, StringComparison.Ordinal))
            return item;
        return null;
    }

    private long PartBytes(Item item)
    {
        var part = Path.Combine(directory, item.VideoStored + ".part");
        return File.Exists(part) ? new FileInfo(part).Length : 0;
    }

    /// <summary>MP4 и MOV начинаются с атома («ftyp», у старых MOV «moov», «mdat», «wide» или «free») с пятого байта, WebM — с метки EBML.</summary>
    private static bool LooksLikeVideo(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 4 && head[..4].SequenceEqual((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
            return true;
        if (head.Length < 8)
            return false;
        var atom = head[4..8];
        return atom.SequenceEqual("ftyp"u8) || atom.SequenceEqual("moov"u8) || atom.SequenceEqual("mdat"u8)
            || atom.SequenceEqual("wide"u8) || atom.SequenceEqual("free"u8);
    }

    public StudyFacts? Facts(string id)
    {
        if (!IdOk(id))
            return null;
        lock (gate)
        {
            var item = Find(id);
            return item is null ? null : ToFacts(item);
        }
    }

    public void Remember(string id, int? minutes, int? channels, int? listRubles)
    {
        if (!IdOk(id))
            return;
        lock (gate)
        {
            var item = Find(id);
            if (item is null || item.Measured)
                return;
            item.Measured = true;
            item.Minutes = minutes;
            item.Channels = channels;
            item.ListRubles = item.SenderName.Length == 0 ? listRubles : null;
            Save();
        }
    }

    public StudyFault Accept(string id, int rubles, int waitMinutes, DateTimeOffset now)
    {
        if (!StudyReply.WaitOk(waitMinutes))
            return StudyFault.Wait;
        if (rubles is < 1 or > 1_000_000)
            return StudyFault.Price;
        if (!IdOk(id))
            return StudyFault.Missing;

        lock (gate)
        {
            var item = Find(id);
            if (item is null || item.SenderName.Length > 0)
                return StudyFault.Missing;
            if (item.AgreedRubles is not null && item.WaitMinutes is not null)
                return StudyFault.Closed;
            item.AgreedRubles = rubles;
            item.WaitMinutes = waitMinutes;
            item.AcceptedAt = now;
            Save();
            return StudyFault.None;
        }
    }

    public StudyFault SetAgreed(string id, int rubles)
    {
        if (rubles is < 1 or > 1_000_000)
            return StudyFault.Price;
        if (!IdOk(id))
            return StudyFault.Missing;

        lock (gate)
        {
            var item = Find(id);
            if (item is null || item.SenderName.Length == 0)
                return StudyFault.Missing;
            if (item.Conclusion is not null)
                return StudyFault.Closed;
            item.AgreedRubles = rubles;
            Save();
            return StudyFault.None;
        }
    }

    public int ChargedTo(string login)
    {
        lock (gate)
        {
            var sum = 0;
            foreach (var item in state.Items)
            {
                if (item.ClientLogin.Equals(login, StringComparison.Ordinal))
                    sum += item.ChargedRubles ?? 0;
            }

            return sum;
        }
    }

    public StudyFault Conclude(string id, string text, DateTimeOffset now, int? charge)
    {
        var clean = text.Trim();
        if (clean.Length is < 1 or > 4000)
            return StudyFault.Text;
        if (!IdOk(id))
            return StudyFault.Missing;

        lock (gate)
        {
            var item = Find(id);
            if (item is null)
                return StudyFault.Missing;
            if (item.Conclusion is not null)
            {
                // Повторная запись меняет текст. Списание и время первой отправки остаются.
                if (!string.Equals(item.Conclusion, clean, StringComparison.Ordinal))
                {
                    item.Conclusion = clean;
                    Save();
                }

                return StudyFault.None;
            }

            item.Conclusion = clean;
            item.ConcludedAt = now;
            if (charge is int rubles)
                item.ChargedRubles = rubles;
            Save();
            return StudyFault.None;
        }
    }

    private Item? Find(string id) =>
        state.Items.FirstOrDefault(entry => entry.Id.Equals(id, StringComparison.Ordinal));

    private static bool StartsAsRecording(string full)
    {
        Span<byte> head = stackalloc byte[Scanlink.Edf.EdfReader.SignatureBytes];
        using var input = File.OpenRead(full);
        return input.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length
            && Scanlink.Edf.EdfReader.Recognizes(head);
    }

    private static long CopyLimited(Stream content, string full)
    {
        using var output = File.Create(full);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = content.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > MaxBytes)
                return -1;
            output.Write(buffer, 0, read);
        }

        return total;
    }

    private void Save()
    {
        var temp = indexPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, Json));
        File.Move(temp, indexPath, overwrite: true);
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

    private static StudyCard ToCard(Item item)
    {
        var reply = item.SenderName.Length == 0 && item.AgreedRubles is int money && item.WaitMinutes is int wait
            ? StudyReply.Sentence(wait, money)
            : null;
        string? reading = null;
        if (item.Measured)
        {
            reading = item.Minutes is int minutes && item.Channels is int channels
                ? $"{StudyNotice.Length(minutes)}, {channels} кан."
                : "Файл не разобрался";
        }

        return new StudyCard(
            item.Id,
            item.ClientName,
            item.FileName,
            item.Note,
            item.RequestedAt,
            item.Conclusion,
            item.ConcludedAt,
            item.SenderName,
            item.Minutes,
            item.Channels,
            item.ListRubles,
            item.AgreedRubles,
            item.WaitMinutes,
            item.ChargedRubles,
            reply,
            reading,
            item.Sex,
            item.AgeYears,
            item.AgeMonths,
            item.Diagnosis,
            item.VideoName,
            item.VideoReady,
            item.ProtocolReady,
            item.SignedReady,
            item.DeliveredAt is not null,
            item.SignedReady && (!item.SignedReleased || item.SignedAt > item.DeliveredAt),
            item.DeliveredAt is not null && !item.AnswerSeen,
            item.Unsigned && item.DeliveredAt is not null,
            item.TapeReady,
            UnsignedSent(item),
            SignedSent(item));
    }

    private static StudyFacts ToFacts(Item item) => new(
        item.Id,
        item.ClientLogin,
        item.SenderName,
        item.Measured,
        item.Minutes,
        item.Channels,
        item.ListRubles,
        item.AgreedRubles,
        item.WaitMinutes,
        item.ChargedRubles,
        item.Conclusion is not null);

    private static bool LooksLikePdf(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 5
        && bytes[0] == (byte)'%'
        && bytes[1] == (byte)'P'
        && bytes[2] == (byte)'D'
        && bytes[3] == (byte)'F'
        && bytes[4] == (byte)'-';

    private static bool IdOk(string id) =>
        id.Length == 32 && id.All(static letter => letter is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private sealed class State
    {
        public List<Item> Items { get; set; } = [];
    }

    private sealed class Item
    {
        public string Id { get; set; } = "";
        public string ClientLogin { get; set; } = "";
        public string ClientName { get; set; } = "";
        public string FileName { get; set; } = "";
        public string Stored { get; set; } = "";
        public string Note { get; set; } = "";
        public DateTimeOffset RequestedAt { get; set; }
        public string? Conclusion { get; set; }
        public DateTimeOffset? ConcludedAt { get; set; }
        public string SenderName { get; set; } = "";
        public bool Measured { get; set; }
        public int? Minutes { get; set; }
        public int? Channels { get; set; }
        public int? ListRubles { get; set; }
        public int? AgreedRubles { get; set; }
        public int? WaitMinutes { get; set; }
        public DateTimeOffset? AcceptedAt { get; set; }
        public int? ChargedRubles { get; set; }
        public string Sex { get; set; } = "";
        public int? AgeYears { get; set; }
        public int? AgeMonths { get; set; }
        public string Diagnosis { get; set; } = "";
        public string VideoName { get; set; } = "";
        public string VideoStored { get; set; } = "";
        public long VideoTotal { get; set; }
        public bool VideoReady { get; set; }
        public List<long> TelegramMessages { get; set; } = [];
        public List<string> Shots { get; set; } = [];
        public bool ProtocolReady { get; set; }
        public bool TapeReady { get; set; }
        public bool SignedReady { get; set; }
        public DateTimeOffset? SignedAt { get; set; }
        public DateTimeOffset? DeliveredAt { get; set; }
        public bool UnsignedReleased { get; set; }
        public bool SignedReleased { get; set; }
        public bool Unsigned { get; set; }
        public bool AnswerSeen { get; set; }
    }
}
