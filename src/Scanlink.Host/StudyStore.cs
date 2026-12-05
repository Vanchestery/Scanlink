using System.Text.Json;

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
    bool VideoReady = false);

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
        return new StudyStore(directory, Load(index));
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
                return StudyFault.Closed;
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
            item.VideoReady);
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
    }
}
