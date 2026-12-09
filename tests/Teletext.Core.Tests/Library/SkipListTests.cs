using Teletext.Core.Library;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Tests.Library;

public sealed class SkipListTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "teletext-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static VideoCoverage Video(string path, Verdict verdict) => new(path, 1, 1, "S01E01", "", verdict, [], "en");

    [Fact]
    public void A_skipped_video_is_no_gap_and_leaves_the_verdict_counts()
    {
        var skips = new SkipList();
        skips.Add(@"X:\TV\Show\Show - S01E01.mkv");
        var title = new TitleCoverage("Show", "Show", @"X:\TV\Show", LibraryKind.Tv, false,
        [
            Video(@"X:\TV\Show\Show - S01E01.mkv", Verdict.Missing),
            Video(@"X:\TV\Show\Show - S01E02.mkv", Verdict.Missing),
        ]);

        var marked = new LibraryReport([title]).WithSkips(skips).Titles[0];

        Assert.Equal(1, marked.GapCount);
        Assert.Equal(1, marked.SkippedCount);
        Assert.Equal(1, marked.Count(Verdict.Missing));
        Assert.False(marked.Videos[0].IsGap);
        Assert.False(marked.Videos[0].HasStray);
    }

    [Fact]
    public void Skips_persist_match_any_case_and_unskip_by_folder()
    {
        var path = Path.Combine(_folder, "skips.json");
        var skips = new SkipList(path);
        skips.Add(@"X:\TV\Show\Show - S01E01.mkv");
        skips.Add(@"X:\TV\Show Two\Show Two - S01E01.mkv");

        var reloaded = new SkipList(path);
        Assert.True(reloaded.Contains(@"x:\tv\show\show - s01e01.mkv"));

        Assert.Equal(1, reloaded.RemoveUnder(@"X:\TV\Show\"));
        Assert.Equal(1, new SkipList(path).Count);
        Assert.True(new SkipList(path).Contains(@"X:\TV\Show Two\Show Two - S01E01.mkv"));
    }

    [Fact]
    public void A_broken_file_reads_as_no_skips()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "skips.json");
        File.WriteAllText(path, "{ not json");

        Assert.Equal(0, new SkipList(path).Count);
    }
}
