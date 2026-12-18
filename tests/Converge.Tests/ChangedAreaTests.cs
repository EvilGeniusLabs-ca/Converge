using Converge.Sessions;

namespace Converge.Tests;

public class ChangedAreaTests
{
    [Fact]
    public void Starts_empty_and_takes_the_first_change_as_it_is()
    {
        var area = ChangedArea.Empty;
        Assert.True(area.IsEmpty);

        area.Add(10, 20, 30, 40);

        Assert.False(area.IsEmpty);
        Assert.Equal((10, 20, 30, 40), (area.Left, area.Top, area.Right, area.Bottom));
    }

    [Fact]
    public void Grows_to_hold_every_change()
    {
        var area = ChangedArea.Empty;
        area.Add(10, 20, 30, 40);
        area.Add(5, 25, 12, 60);

        Assert.Equal((5, 20, 30, 60), (area.Left, area.Top, area.Right, area.Bottom));
    }

    [Fact]
    public void Adding_an_empty_area_changes_nothing()
    {
        var area = ChangedArea.Empty;
        area.Add(ChangedArea.Empty);
        Assert.True(area.IsEmpty);

        area.Add(1, 1, 2, 2);
        area.Add(ChangedArea.Empty);
        Assert.Equal((1, 1, 2, 2), (area.Left, area.Top, area.Right, area.Bottom));
    }

    [Fact]
    public void Within_cuts_to_the_screen_and_is_empty_when_nothing_is_left()
    {
        var area = ChangedArea.Empty;
        area.Add(-5, -5, 2000, 1200);

        var cut = area.Within(1920, 1080);
        Assert.Equal((0, 0, 1919, 1079), (cut.Left, cut.Top, cut.Right, cut.Bottom));

        var outside = ChangedArea.Empty;
        outside.Add(3000, 3000, 3100, 3100);
        Assert.True(outside.Within(1920, 1080).IsEmpty);
    }

    [Fact]
    public void All_covers_the_whole_screen()
    {
        var all = ChangedArea.All(1920, 1080);
        Assert.Equal((0, 0, 1919, 1079), (all.Left, all.Top, all.Right, all.Bottom));
        Assert.True(ChangedArea.All(0, 0).IsEmpty);
    }
}
