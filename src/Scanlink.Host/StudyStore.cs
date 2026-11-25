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
}

public sealed record StudyCard(
    string Id,
    string ClientName,
    string FileName,
    string Note,
    DateTimeOffset RequestedAt,
    string? Conclusion,
    DateTimeOffset? ConcludedAt,
    string SenderName = "");

public sealed record StudyResult(StudyFault Fault, StudyCard? Card);

/// <summary>
/// Запросы клиентов. Файл лежит рядом с учётными записями, вне репозитория.
/// Имя из шапки EDF сюда не переносится.
/// </summary>
public sealed class StudyStore
{
    public const long MaxBytes = 256L * 1024 * 1024;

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

    public StudyResult Add(string clientLogin, string clientName, string fileName, Stream content, string note, DateTimeOffset now, string senderName = "")
    {
        var cleanName = clientName.Trim();
        var cleanSender = senderName.Trim();
        if (!PracticeStore.NameOk(cleanName))
            return new StudyResult(StudyFault.Name, null);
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

    public StudyFault Conclude(string id, string text, DateTimeOffset now)
    {
        var clean = text.Trim();
        if (clean.Length is < 1 or > 4000)
            return StudyFault.Text;
        if (!IdOk(id))
            return StudyFault.Missing;

        lock (gate)
        {
            var item = state.Items.FirstOrDefault(entry => entry.Id.Equals(id, StringComparison.Ordinal));
            if (item is null)
                return StudyFault.Missing;
            if (item.Conclusion is not null)
                return StudyFault.Closed;
            item.Conclusion = clean;
            item.ConcludedAt = now;
            Save();
            return StudyFault.None;
        }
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

    private static StudyCard ToCard(Item item) => new(
        item.Id,
        item.ClientName,
        item.FileName,
        item.Note,
        item.RequestedAt,
        item.Conclusion,
        item.ConcludedAt,
        item.SenderName);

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
    }
}
