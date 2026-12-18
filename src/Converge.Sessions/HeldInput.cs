namespace Converge.Sessions
{
    // Keys and buttons pressed on the remote and not yet released. When focus
    // leaves the session - Alt+Tab to another program, a click elsewhere in
    // Converge, another tab - the release never comes to the session, and the
    // server would keep them held: a stuck Alt or Ctrl that turns every later key
    // into a shortcut. The session releases whatever is left here instead.
    // Used from the UI thread only.
    public sealed class HeldInput<T> where T : notnull
    {
        private readonly HashSet<T> _held = [];

        public int Count => _held.Count;

        public void Pressed(T input) => _held.Add(input);

        public void Released(T input) => _held.Remove(input);

        // Everything still held, which is then forgotten
        public IReadOnlyList<T> TakeAll()
        {
            var all = _held.ToList();
            _held.Clear();
            return all;
        }
    }
}
