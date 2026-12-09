using System.Text;
using Teletext.Core.Subtitles;
using Teletext.Core.Writing;

namespace Teletext.Core.Tests.Writing;

public sealed class WritingTests : IDisposable
{
    private const string Video = @"X:\Films\Film (1999)\Film (1999) [Bluray-1080p].mkv";
    private const string Target = @"X:\Films\Film (1999)\Film (1999) [Bluray-1080p].en.srt";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "teletext-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSubtitleFiles _files = new();

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private Ledger NewLedger() => new(Path.Combine(_folder, "ledger.json"), _files);

    [Fact]
    public void Plex_names_keep_the_video_stem()
    {
        Assert.Equal(Target, SubtitleWriter.PlexName(Video));
        Assert.Equal(@"X:\Films\Film (1999)\Film (1999) [Bluray-1080p].en.sdh.srt", SubtitleWriter.PlexName(Video, TrackRole.Sdh));
    }

    [Fact]
    public void Writes_through_a_temp_file_and_records_the_hash()
    {
        var ledger = NewLedger();
        var bytes = Encoding.UTF8.GetBytes("1\r\n00:00:01,000 --> 00:00:02,000\r\nHi.\r\n\r\n");

        var result = new SubtitleWriter(_files, ledger).Write(Video, bytes, TrackRole.Full, "opensubtitles:123");

        Assert.Equal(WriteOutcome.Written, result.Outcome);
        Assert.Equal(["create " + Target + ".teletext.tmp", $"move {Target}.teletext.tmp -> {Target}"], _files.Calls);
        Assert.Equal(bytes, _files.Files[Target]);
        var entry = Assert.Single(NewLedger().Entries);
        Assert.Equal((LedgerAction.Wrote, Target, Ledger.Hash(bytes), "opensubtitles:123"), (entry.Action, entry.Path, entry.Sha256, entry.Source));
    }

    [Fact]
    public void Never_overwrites_a_subtitle()
    {
        _files.Files[Target] = [1, 2, 3];

        var result = new SubtitleWriter(_files, NewLedger()).Write(Video, [9], TrackRole.Full, "x");

        Assert.Equal(WriteOutcome.TargetExists, result.Outcome);
        Assert.Equal([1, 2, 3], _files.Files[Target]);
        Assert.Empty(_files.Calls);
    }

    [Fact]
    public void A_leftover_temp_file_from_a_dead_write_is_cleared()
    {
        _files.Files[Target + ".teletext.tmp"] = [0];

        new SubtitleWriter(_files, NewLedger()).Write(Video, [7], TrackRole.Full, "x");

        Assert.Equal([7], _files.Files[Target]);
        Assert.False(_files.Exists(Target + ".teletext.tmp"));
    }

    [Fact]
    public void Undo_deletes_a_written_file_only_while_it_is_unchanged()
    {
        var ledger = NewLedger();
        var writer = new SubtitleWriter(_files, ledger);
        var entry = writer.Write(Video, [1], TrackRole.Full, "x").Entry!;
        _files.Files[Target] = [1, 1];

        Assert.Equal(UndoResult.Changed, ledger.Undo(entry.Id));
        Assert.True(_files.Exists(Target));

        _files.Files[Target] = [1];
        Assert.Equal(UndoResult.Done, ledger.Undo(entry.Id));
        Assert.False(_files.Exists(Target));
        Assert.Equal(UndoResult.AlreadyUndone, NewLedger().Undo(entry.Id));
    }

    [Fact]
    public void Adopt_renames_a_stray_and_undo_puts_it_back()
    {
        var stray = @"X:\Films\Film (1999)\Film.1999.1080p.BluRay.x264.YIFY.srt";
        _files.Files[stray] = [5, 5];
        var ledger = NewLedger();

        var result = new SubtitleWriter(_files, ledger).Adopt(Video, stray);

        Assert.Equal(WriteOutcome.Written, result.Outcome);
        Assert.Equal([5, 5], _files.Files[Target]);
        Assert.False(_files.Exists(stray));
        Assert.Equal((LedgerAction.Renamed, stray), (result.Entry!.Action, result.Entry.PreviousPath));

        Assert.Equal(UndoResult.Done, ledger.Undo(result.Entry.Id));
        Assert.Equal([5, 5], _files.Files[stray]);
        Assert.False(_files.Exists(Target));
    }

    [Fact]
    public void Undo_of_a_rename_stops_when_the_old_name_is_taken()
    {
        var stray = @"X:\Films\Film (1999)\Subs\English.srt";
        _files.Files[stray] = [5];
        var ledger = NewLedger();
        var entry = new SubtitleWriter(_files, ledger).Adopt(Video, stray).Entry!;
        _files.Files[stray] = [6];

        Assert.Equal(UndoResult.Blocked, ledger.Undo(entry.Id));
        Assert.True(_files.Exists(Target));
    }

    [Fact]
    public void Undo_of_a_file_already_gone_reports_missing()
    {
        var ledger = NewLedger();
        var entry = new SubtitleWriter(_files, ledger).Write(Video, [1], TrackRole.Full, "x").Entry!;
        _files.Files.Remove(Target);

        Assert.Equal(UndoResult.Missing, ledger.Undo(entry.Id));
    }
}
