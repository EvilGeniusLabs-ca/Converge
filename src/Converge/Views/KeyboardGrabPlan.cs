using System;
using System.Collections.Generic;

namespace Converge.Views
{
    public enum GrabStep { None, Grab, Ungrab }

    // When the Linux keyboard grab (SystemKeys.Linux.cs) is taken and let go. Kept
    // apart from the X calls so it can be tested anywhere.
    //
    // The grab is wanted while a session has the keyboard and Converge's window is
    // the active one. It is let go only once every key pressed during it is up
    // again, as on Windows: a key whose press was taken keeps its release taken.
    // Let go with Super still held, the desktop would see Super come up alone and
    // open its launcher; with Alt held, Alt would be stuck down locally.
    public sealed class KeyboardGrabPlan
    {
        // Keys pressed while the grab had the keyboard
        private readonly HashSet<int> _taken = [];

        public bool IsGrabbed { get; private set; }

        // Every key event the grab reads came through the grab
        public void Pressed(int keycode) => _taken.Add(keycode);

        public void Released(int keycode) => _taken.Remove(keycode);

        // isDown asks the server whether a key is down now: a release the grab
        // never saw (the server ends a grab by itself when the window is hidden)
        // must not keep the grab forever
        public GrabStep Next(bool wanted, Func<int, bool> isDown)
        {
            if (wanted)
                return IsGrabbed ? GrabStep.None : GrabStep.Grab;
            if (!IsGrabbed)
                return GrabStep.None;
            _taken.RemoveWhere(key => !isDown(key));
            return _taken.Count == 0 ? GrabStep.Ungrab : GrabStep.None;
        }

        public void Grabbed() => IsGrabbed = true;

        public void LetGo()
        {
            IsGrabbed = false;
            _taken.Clear();
        }

        // The server may have ended the grab without telling us (the window was
        // minimized): back in front, grab again
        public void MayHaveLost() => IsGrabbed = false;
    }
}
