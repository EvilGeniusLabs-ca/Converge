using Converge.Sessions;

namespace Converge.Tests;

public sealed class HeldInputTests
{
    [Fact]
    public void Keys_released_normally_are_not_held()
    {
        var held = new HeldInput<int>();
        held.Pressed(0x38);
        held.Released(0x38);

        Assert.Empty(held.TakeAll());
    }

    [Fact]
    public void Keys_still_down_are_taken_once()
    {
        var held = new HeldInput<int>();
        held.Pressed(0x38);
        held.Pressed(0x1D);
        held.Pressed(0x1D);

        Assert.Equal([0x1D, 0x38], held.TakeAll().Order());
        Assert.Empty(held.TakeAll());
    }

    [Fact]
    public void A_release_with_no_press_is_ignored()
    {
        var held = new HeldInput<int>();
        held.Released(0x38);

        Assert.Equal(0, held.Count);
    }
}
