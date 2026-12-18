namespace Converge.Sessions
{
    // Turns scroll amounts into whole wheel notches, for VNC, which only knows
    // notches. A mouse wheel gives 1 per notch and goes straight through (a fast
    // spin reported as 2 gives two); a precision touchpad gives small fractions,
    // which are added up so a notch is sent per whole step. Every touchpad event
    // used to be sent as a full notch, far too fast (2026-10-07). A change of
    // direction starts the count again, so reversing is never held back.
    public sealed class WheelSteps
    {
        private double _total;

        // The notches to send for this amount: positive, negative, or none yet
        public int Add(double delta)
        {
            if (delta == 0 || double.IsNaN(delta))
                return 0;
            if (Math.Sign(delta) != Math.Sign(_total))
                _total = 0;
            _total += delta;
            // A little allowance, so ten steps of 0.1 make a notch despite rounding
            var notches = (int)Math.Truncate(_total + Math.Sign(_total) * 1e-9);
            _total -= notches;
            return notches;
        }

        public void Reset() => _total = 0;
    }
}
