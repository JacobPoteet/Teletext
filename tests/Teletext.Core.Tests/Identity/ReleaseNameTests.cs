using Teletext.Core.Identity;

namespace Teletext.Core.Tests.Identity;

public class ReleaseNameTests
{
    [Theory]
    [InlineData("Andor - S01E01 - Kassa WEBDL-2160p.mkv", RipSource.Web, "2160p")]
    [InlineData("Widow's Bay - S01E01 - Welcome to Widow's Bay! WEBRip-1080p.mkv", RipSource.Web, "1080p")]
    [InlineData("Chainsaw Man - S01E01 - DOG & CHAINSAW HDTV-2160p.mkv", RipSource.Hdtv, "2160p")]
    [InlineData("An Idiot Abroad - S01E01 - China Bluray-1080p.mkv", RipSource.BluRay, "1080p")]
    [InlineData("Before Sunrise (1995) [Bluray-1080p].mkv", RipSource.BluRay, "1080p")]
    [InlineData("Alien - Romulus (2024) DV HDR10Plus [WEBDL-2160p].mkv", RipSource.Web, "2160p")]
    [InlineData("Old Show - S01E01 - Pilot DVD.mkv", RipSource.Dvd, "")]
    public void Reads_sonarr_and_radarr_quality_tokens(string name, RipSource source, string resolution)
    {
        var release = ReleaseName.Parse(name);

        Assert.Equal((source, resolution), (release.Source, release.Resolution));
        Assert.Equal("", release.Group);
    }

    [Theory]
    [InlineData("The.Bear.S01E01.1080p.HULU.WEB-DL.DDP5.1.H.264-NTb", RipSource.Web, "1080p", "HULU", "NTb", false)]
    [InlineData("Andor.S01E01.2160p.DSNP.WEB-DL.DDP5.1.Atmos.DV.HDR.H.265-FLUX.mkv", RipSource.Web, "2160p", "DSNP", "FLUX", false)]
    [InlineData("Star.Wars.Episode.5.The.Empire.Strikes.Back.1980.1080p.BrRip.x264.BOKUTOX.YIFY", RipSource.BluRay, "1080p", "", "", false)]
    [InlineData("Burning.2018.1080p.BluRay.REMUX.AVC.DTS-HD.MA.5.1-FGT", RipSource.BluRay, "1080p", "", "FGT", true)]
    [InlineData("Modern.Family.S01E01.720p.HDTV.x264-CTU[rarbg]", RipSource.Hdtv, "720p", "", "CTU", false)]
    [InlineData("Show.S02E03.Episode.1080p.NF.WEBRip.DDP5.1.x264-NTG", RipSource.Web, "1080p", "NF", "NTG", false)]
    public void Reads_scene_names(string name, RipSource source, string resolution, string service, string group, bool remux)
    {
        var release = ReleaseName.Parse(name);

        Assert.Equal((source, resolution, service, group, remux), (release.Source, release.Resolution, release.Service, release.Group, release.IsRemux));
    }

    [Theory]
    [InlineData("Plain Show - S01E01.mkv")]
    [InlineData("Andor - S01E01 - Kassa WEBDL-2160p.mkv")]
    [InlineData("Alien - Romulus (2024) [WEBDL-2160p].mkv")]
    [InlineData("Show.S01E01-S01E02.mkv")]
    public void A_plex_name_separator_is_not_a_group(string name) => Assert.Equal("", ReleaseName.Parse(name).Group);

    [Fact]
    public void Same_source_needs_a_known_source_on_both()
    {
        Assert.True(ReleaseName.Parse("a WEBDL-1080p").SameSource(ReleaseName.Parse("b.WEBRip.x264-X")));
        Assert.False(ReleaseName.Parse("a WEBDL-1080p").SameSource(ReleaseName.Parse("b.BluRay.x264-X")));
        Assert.False(ReleaseName.None.SameSource(ReleaseName.None));
    }
}
