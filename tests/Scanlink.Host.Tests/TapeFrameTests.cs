using System.Diagnostics;

namespace Scanlink.Host.Tests;

public class TapeFrameTests
{
    [Fact]
    public void Play_and_the_wheel_glide_and_the_opening_strip_fills_the_paper()
    {
        var root = RepoRoot();
        var script = Path.Combine(root, "tests", "Scanlink.Host.Tests", "tape-frame.mjs");
        var trace = Path.Combine(root, "src", "Scanlink.Web", "wwwroot", "js", "trace.js");
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(script);
        start.ArgumentList.Add(trace);

        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(20_000));
        Assert.True(process.ExitCode == 0, output + error);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Scanlink.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }
}
