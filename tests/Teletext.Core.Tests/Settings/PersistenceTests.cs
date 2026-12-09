using Teletext.Core.Library;
using Teletext.Core.Settings;
using Teletext.Core.Subtitles;

namespace Teletext.Core.Tests.Settings;

public sealed class PersistenceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "teletext-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Settings_round_trip()
    {
        var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        var settings = new TeletextSettings
        {
            Libraries = [new LibraryRoot(@"X:\TV", LibraryKind.Tv), new LibraryRoot(@"X:\Anime", LibraryKind.Tv, IsAnime: true)],
            SkipUhdHdrFilms = false,
            Phosphor = "Green",
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(settings.Libraries, loaded.Libraries);
        Assert.False(loaded.SkipUhdHdrFilms);
        Assert.Equal("Green", loaded.Phosphor);
    }

    [Fact]
    public void Missing_or_corrupt_settings_give_defaults()
    {
        var path = Path.Combine(_folder, "settings.json");
        Assert.True(new SettingsStore(path).Load().SkipUhdHdrFilms);

        Directory.CreateDirectory(_folder);
        File.WriteAllText(path, "{ not json");
        Assert.Empty(new SettingsStore(path).Load().Libraries);
    }

    [Fact]
    public void Probe_cache_round_trips_and_goes_stale_when_the_file_changes()
    {
        var path = Path.Combine(_folder, "probes.json");
        var stamp = new FileStamp(100, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var cache = new ProbeCache();
        cache.Put(@"X:\TV\a.mkv", new CachedProbe(100, stamp.LastWriteUtc, 60, 1920, 1080, false, "ja",
            [new SubtitleTrack(TrackSource.Embedded, "en", TrackFormat.Text, TrackRole.SignsSongs, "ass", "Signs")]));

        cache.Save(path);
        var loaded = ProbeCache.Load(path);

        var probe = loaded.Get(@"X:\TV\a.mkv", stamp);
        Assert.NotNull(probe);
        Assert.Equal(TrackRole.SignsSongs, Assert.Single(probe.Embedded).Role);
        Assert.Null(loaded.Get(@"X:\TV\a.mkv", stamp with { Size = 101 }));
    }

    [Fact]
    public void A_corrupt_probe_cache_is_empty()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "probes.json");
        File.WriteAllText(path, "[1,2");

        Assert.Equal(0, ProbeCache.Load(path).Count);
    }
}
