using Converge.Services;
using Converge.ViewModels;

namespace Converge.Tests;

public sealed class ThirdPartyNoticesTests
{
    private const string Sample = """
        # Third-party notices

        ## Components

        | Component | Version | Licence | Copyright | Project |
        |---|---|---|---|---|
        | Alpha | 1.0 | MIT | Copyright Alpha | https://alpha.example |
        | Beta | 2.0 | MIT or Apache-2.0 (used here under Apache-2.0) | Copyright Beta | https://beta.example |
        | Gamma | - | Public domain | - | https://gamma.example/copyright |

        ## Further notices carried by components

        - [extra.txt](third-party-notices/extra.txt) - code inside Alpha.
        - [gone.txt](third-party-notices/gone.txt) - a file that is not there.

        ## MIT License

        MIT text.

        ## Apache License 2.0

        Apache text.
        """;

    private static IReadOnlyList<NoticeEntry> ParseSample() =>
        ThirdPartyNotices.Parse(Sample, name => name == "extra.txt" ? "Extra notice." : null);

    [Fact]
    public void Components_come_from_the_table_with_their_licence_text()
    {
        var entries = ParseSample();

        Assert.Equal(["Alpha", "Beta", "Gamma", "extra.txt", "gone.txt"], entries.Select(e => e.Title));
        Assert.Equal(new NoticeEntry("Alpha", "MIT", "1.0", "MIT", "Copyright Alpha", "https://alpha.example", "MIT text."), entries[0]);
        Assert.Equal("Apache text.", entries[1].Text);
        Assert.Null(entries[2].Version);
        Assert.Null(entries[2].Copyright);
        Assert.Contains("no licence text", entries[2].Text);
    }

    // ANGLE and libvorbis are both BSD-3-Clause, under different copyright lines
    [Fact]
    public void Two_components_under_one_licence_each_get_their_own_text()
    {
        var entries = ThirdPartyNotices.Parse("""
            ## Components

            | Component | Version | Licence | Copyright | Project |
            |---|---|---|---|---|
            | Natives (ANGLE, graphics) | 1 | BSD-3-Clause | Copyright ANGLE | https://angle.example |
            | libogg and libvorbis (inside a player) | 2 | BSD-3-Clause | Copyright Xiph | https://xiph.example |

            ## BSD 3-Clause License (ANGLE)

            ANGLE text.

            ## BSD 3-Clause License (libogg and libvorbis)

            Xiph text.
            """, _ => null);

        Assert.Equal(["ANGLE text.", "Xiph text."], entries.Select(e => e.Text));
    }

    [Fact]
    public void Further_notice_files_are_read_and_a_missing_one_says_so()
    {
        var entries = ParseSample();

        Assert.Equal("Extra notice.", entries[3].Text);
        Assert.Equal("Further notices - code inside Alpha.", entries[3].Summary);
        Assert.Null(entries[3].ProjectUrl);
        Assert.Contains("missing", entries[4].Text);
    }

    // The real, embedded notices: every component has its licence text, and every
    // notice file built into the executable is listed and readable.
    [Fact]
    public void Embedded_notices_are_complete()
    {
        var entries = ThirdPartyNotices.Load();
        var components = entries.Where(e => e.Licence is not null).ToList();
        var files = entries.Where(e => e.Licence is null).ToList();

        Assert.NotEmpty(components);
        Assert.All(components, e => Assert.NotNull(e.ProjectUrl));
        Assert.All(components.Where(e => e.Licence != "Public domain"),
            e => Assert.DoesNotContain("no licence text", e.Text));
        Assert.All(files, e => Assert.DoesNotContain("is missing from this copy", e.Text));

        var embeddedFiles = typeof(ThirdPartyNotices).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ThirdPartyNotices.ResourcePrefix) && n.EndsWith(".txt"))
            .Select(n => n[ThirdPartyNotices.ResourcePrefix.Length..])
            .Order();
        Assert.Equal(embeddedFiles, files.Select(e => e.Title).Order());
    }

    [Fact]
    public async Task Window_opens_on_the_first_entry_and_opens_its_project()
    {
        var links = new FakeLinks();
        var vm = new ThirdPartyNoticesViewModel(ParseSample(), links);

        Assert.Equal("Alpha", vm.Selected?.Title);
        await vm.OpenProjectCommand.ExecuteAsync(null);
        Assert.Equal(["https://alpha.example"], links.Opened);

        vm.Selected = vm.Entries[3];
        Assert.False(vm.OpenProjectCommand.CanExecute(null));
    }

    [Fact]
    public void About_opens_the_notices_and_the_window_closes_on_request()
    {
        var shown = 0;
        var about = new AboutViewModel(new FakeLinks(), () => { shown++; return Task.CompletedTask; }, new SilentMusic());
        about.ShowNoticesCommand.Execute(null);
        Assert.Equal(1, shown);

        var vm = new ThirdPartyNoticesViewModel([], new FakeLinks());
        var closed = false;
        vm.CloseRequested += _ => closed = true;
        vm.CloseCommand.Execute(null);
        Assert.Null(vm.Selected);
        Assert.True(closed);
    }

    private sealed class SilentMusic : IAboutMusic
    {
        public void Start() { }
        public void Stop() { }
    }

    private sealed class FakeLinks : ILinkOpener
    {
        public List<string> Opened { get; } = [];

        public Task OpenAsync(string url)
        {
            Opened.Add(url);
            return Task.CompletedTask;
        }
    }
}
