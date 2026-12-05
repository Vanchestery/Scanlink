namespace Scanlink.Host.Tests;

public class VideoUploadTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Video_arrives_in_pieces_and_continues_after_a_break()
    {
        using var shelf = Shelf.Open();
        var id = shelf.Study("lena");
        byte[] video = [0, 0, 0, 24, .. "ftypisom"u8, .. Enumerable.Range(0, 100).Select(static b => (byte)b)];

        var start = shelf.Store.StartVideo(id, "lena", DoorRole.Client, "night.mp4", video.Length);
        var first = shelf.Store.AppendVideo(id, "lena", DoorRole.Client, 0, video.AsSpan(0, 40));
        var again = shelf.Store.StartVideo(id, "lena", DoorRole.Client, "night.mp4", video.Length);
        var stale = shelf.Store.AppendVideo(id, "lena", DoorRole.Client, 0, video.AsSpan(0, 40));
        var hidden = shelf.Store.OpenVideo(id, "yan", DoorRole.Doctor);
        var last = shelf.Store.AppendVideo(id, "lena", DoorRole.Client, 40, video.AsSpan(40));

        Assert.Equal(StudyFault.None, start);
        Assert.Equal(new VideoProgress(40, video.Length, false), first.Progress);
        Assert.Equal(StudyFault.None, again);
        Assert.Equal(StudyFault.Offset, stale.Fault);
        Assert.Equal(40, stale.Progress.Received);
        Assert.Null(hidden);
        Assert.Equal(new VideoProgress(video.Length, video.Length, true), last.Progress);
        Assert.True(shelf.Store.List("yan", DoorRole.Doctor)[0].VideoReady);
        Assert.Equal("night.mp4", shelf.Store.List("lena", DoorRole.Client)[0].VideoName);

        var opened = shelf.Store.OpenVideo(id, "yan", DoorRole.Doctor);
        using var copy = new MemoryStream();
        using (opened!.Value.Stream)
            opened.Value.Stream.CopyTo(copy);
        Assert.Equal(video, copy.ToArray());
        Assert.Equal("video/mp4", opened.Value.ContentType);
        Assert.Equal(StudyFault.Closed, shelf.Store.StartVideo(id, "lena", DoorRole.Client, "other.mp4", 10));
    }

    [Fact]
    public void Only_the_owner_sends_a_real_video()
    {
        using var shelf = Shelf.Open();
        var id = shelf.Study("lena");

        Assert.Equal(StudyFault.Type, shelf.Store.StartVideo(id, "lena", DoorRole.Client, "scan.pdf", 100));
        Assert.Equal(StudyFault.Size, shelf.Store.StartVideo(id, "lena", DoorRole.Client, "night.mp4", StudyStore.MaxVideoBytes + 1));
        Assert.Equal(StudyFault.Missing, shelf.Store.StartVideo(id, "mira", DoorRole.Client, "night.mp4", 100));
        Assert.Equal(StudyFault.None, shelf.Store.StartVideo(id, "lena", DoorRole.Client, "night.mp4", 100));
        Assert.Equal(StudyFault.Type, shelf.Store.AppendVideo(id, "lena", DoorRole.Client, 0, "%PDF-1.7 renamed"u8).Fault);
        Assert.Equal(StudyFault.Missing, shelf.Store.AppendVideo(id, "mira", DoorRole.Client, 0, "x"u8).Fault);
        Assert.False(shelf.Store.List("lena", DoorRole.Client)[0].VideoReady);
        Assert.Equal(0, shelf.Store.Video(id, "lena", DoorRole.Client)!.Value.Received);
    }

    [Fact]
    public void Webm_is_recognized_by_its_first_bytes()
    {
        using var shelf = Shelf.Open();
        var id = shelf.Study("lena");
        byte[] video = [0x1A, 0x45, 0xDF, 0xA3, 1, 2, 3, 4];

        shelf.Store.StartVideo(id, "lena", DoorRole.Client, "night.webm", video.Length);
        var done = shelf.Store.AppendVideo(id, "lena", DoorRole.Client, 0, video);

        var opened = shelf.Store.OpenVideo(id, "lena", DoorRole.Client);
        using var stream = opened!.Value.Stream;

        Assert.True(done.Progress.Done);
        Assert.Equal("video/webm", opened.Value.ContentType);
    }

    private sealed class Shelf(string directory, StudyStore store) : IDisposable
    {
        public StudyStore Store { get; } = store;

        public static Shelf Open()
        {
            var directory = Path.Combine(Path.GetTempPath(), "scanlink-video-" + Guid.NewGuid().ToString("N"));
            return new Shelf(directory, StudyStore.Open(directory));
        }

        public string Study(string login)
        {
            using var file = new MemoryStream("0       edf"u8.ToArray());
            return Store.Add(login, "Лена", "night.edf", file, "", Now, "", "Женский", 30).Card!.Id;
        }

        public void Dispose()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
