using Converge.Views;

namespace Converge.Tests;

// When the Linux keyboard grab is taken and let go (SystemKeys.Linux.cs)
public class KeyboardGrabPlanTests
{
    private const int SuperL = 133, Tab = 23, ShiftL = 50;

    private static GrabStep Next(KeyboardGrabPlan plan, bool wanted, params int[] down) =>
        plan.Next(wanted, key => Array.IndexOf(down, key) >= 0);

    private static KeyboardGrabPlan Grabbed()
    {
        var plan = new KeyboardGrabPlan();
        Assert.Equal(GrabStep.Grab, Next(plan, true));
        plan.Grabbed();
        return plan;
    }

    [Fact]
    public void Grabs_once_while_wanted()
    {
        var plan = Grabbed();
        Assert.Equal(GrabStep.None, Next(plan, true));
    }

    [Fact]
    public void Nothing_to_let_go_when_never_grabbed()
    {
        Assert.Equal(GrabStep.None, Next(new KeyboardGrabPlan(), false));
    }

    [Fact]
    public void Lets_go_at_once_with_no_key_held()
    {
        var plan = Grabbed();
        plan.Pressed(Tab);
        plan.Released(Tab);
        Assert.Equal(GrabStep.Ungrab, Next(plan, false));
    }

    // Let go with Super held, the desktop would see Super come up alone and open
    // its launcher
    [Fact]
    public void A_key_pressed_during_the_grab_keeps_it_until_released()
    {
        var plan = Grabbed();
        plan.Pressed(SuperL);
        Assert.Equal(GrabStep.None, Next(plan, false, SuperL));
        plan.Released(SuperL);
        Assert.Equal(GrabStep.Ungrab, Next(plan, false));
    }

    [Fact]
    public void Repeats_do_not_count_as_more_presses()
    {
        var plan = Grabbed();
        plan.Pressed(SuperL);
        plan.Pressed(SuperL);
        plan.Pressed(SuperL);
        plan.Released(SuperL);
        Assert.Equal(GrabStep.Ungrab, Next(plan, false));
    }

    // Held before the grab began: its press went to the desktop, so its release
    // need not be kept from it
    [Fact]
    public void A_key_held_from_before_the_grab_does_not_keep_it()
    {
        var plan = Grabbed();
        Assert.Equal(GrabStep.Ungrab, Next(plan, false, ShiftL));
    }

    // The server ends a grab by itself when the window is hidden; the release then
    // never comes through
    [Fact]
    public void A_release_never_seen_does_not_keep_the_grab()
    {
        var plan = Grabbed();
        plan.Pressed(SuperL);
        Assert.Equal(GrabStep.Ungrab, Next(plan, false));
    }

    [Fact]
    public void Grabs_again_after_coming_back_to_the_front()
    {
        var plan = Grabbed();
        plan.MayHaveLost();
        Assert.Equal(GrabStep.Grab, Next(plan, true));
    }

    [Fact]
    public void Wanted_again_while_waiting_for_a_release_keeps_the_grab()
    {
        var plan = Grabbed();
        plan.Pressed(SuperL);
        Assert.Equal(GrabStep.None, Next(plan, false, SuperL));
        Assert.Equal(GrabStep.None, Next(plan, true, SuperL));
    }
}
