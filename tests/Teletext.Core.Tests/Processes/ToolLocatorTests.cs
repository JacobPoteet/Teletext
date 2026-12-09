using Teletext.Core.Processes;

namespace Teletext.Core.Tests.Processes;

public class ToolLocatorTests
{
    private static readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase)
    {
        @"C:\Tools\ffprobe.exe",
        @"C:\Users\u\AppData\Local\Microsoft\WinGet\Links\ffprobe.exe",
        @"D:\Portable\ffprobe.exe",
    };

    [Fact]
    public void Finds_a_bare_name_on_path()
    {
        Assert.Equal(@"C:\Tools\ffprobe.exe", ToolLocator.Resolve("ffprobe.exe", @"C:\Windows;""C:\Tools""", [], Files.Contains));
    }

    [Fact]
    public void Falls_back_to_the_winget_links_folder()
    {
        var links = ToolLocator.WingetLinks(@"C:\Users\u\AppData\Local");

        Assert.Equal(links + @"\ffprobe.exe", ToolLocator.Resolve("ffprobe.exe", @"C:\Windows", [links], Files.Contains));
    }

    [Fact]
    public void A_full_path_is_used_as_given_or_not_at_all()
    {
        Assert.Equal(@"D:\Portable\ffprobe.exe", ToolLocator.Resolve(@"D:\Portable\ffprobe.exe", "", [], Files.Contains));
        Assert.Null(ToolLocator.Resolve(@"E:\Missing\ffprobe.exe", @"D:\Portable", [], Files.Contains));
    }

    [Fact]
    public void A_tool_on_the_saved_path_only_is_found_without_a_restart()
    {
        var path = ToolLocator.JoinPaths(@"C:\Windows", null, "", @"C:\Tools");

        Assert.Equal(@"C:\Tools\ffprobe.exe", ToolLocator.Resolve("ffprobe.exe", path, [], Files.Contains));
    }

    [Fact]
    public void Saved_paths_expand_their_variables()
    {
        var windows = Environment.GetEnvironmentVariable("SystemRoot")!;

        Assert.Equal(windows + @"\System32", ToolLocator.JoinPaths(@"%SystemRoot%\System32"));
    }

    [Fact]
    public void Winget_links_its_commands_under_local_appdata() =>
        Assert.Equal(@"C:\Users\u\AppData\Local\Microsoft\WinGet\Links", ToolLocator.WingetLinks(@"C:\Users\u\AppData\Local"));

    [Fact]
    public void Missing_everywhere_gives_null()
    {
        Assert.Null(ToolLocator.Resolve("ffmpeg.exe", @"C:\Tools", [], Files.Contains));
        Assert.Null(ToolLocator.Resolve(" ", @"C:\Tools", [], Files.Contains));
    }
}
