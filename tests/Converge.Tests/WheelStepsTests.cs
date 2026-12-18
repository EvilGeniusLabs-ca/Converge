using Converge.Sessions;

namespace Converge.Tests;

// Scroll amounts to VNC wheel notches: a mouse wheel unchanged, a touchpad's small
// steps added up
public class WheelStepsTests
{
    [Fact]
    public void A_mouse_notch_is_sent_at_once()
    {
        var steps = new WheelSteps();
        Assert.Equal(1, steps.Add(1));
        Assert.Equal(-1, steps.Add(-1));
        Assert.Equal(1, steps.Add(1));
    }

    [Fact]
    public void A_fast_spin_sends_every_notch()
    {
        Assert.Equal(3, new WheelSteps().Add(3));
    }

    [Fact]
    public void Touchpad_fractions_add_up_to_a_notch()
    {
        var steps = new WheelSteps();
        var sent = 0;
        for (var i = 0; i < 10; i++)
            sent += steps.Add(0.1);
        Assert.Equal(1, sent);
    }

    [Fact]
    public void Small_steps_send_nothing_until_a_whole_one()
    {
        var steps = new WheelSteps();
        Assert.Equal(0, steps.Add(0.4));
        Assert.Equal(0, steps.Add(0.4));
        Assert.Equal(1, steps.Add(0.4));
    }

    [Fact]
    public void Reversing_starts_the_count_again()
    {
        var steps = new WheelSteps();
        Assert.Equal(0, steps.Add(0.9));
        // The 0.9 one way is not owed against the other way
        Assert.Equal(0, steps.Add(-0.5));
        Assert.Equal(-1, steps.Add(-0.5));
    }
}
