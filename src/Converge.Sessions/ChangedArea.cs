namespace Converge.Sessions
{
    // How a session hands its view the screen: the RGBA pixels, their size, and
    // the area that changed since the view last drew. The pixels are only valid
    // inside the call. RDP and VNC alike.
    public delegate void FrameDrawer(byte[] pixels, int width, int height, ChangedArea changed);

    // The part of a remote screen that changed: the smallest rectangle holding
    // every change added to it, in pixels, edges inclusive. Empty until the first
    // change. Lets the view send the graphics card only what changed - a whole
    // 4K screen is about 33 MB (2026-10-02, redraw lag).
    public struct ChangedArea
    {
        public int Left { get; private set; }
        public int Top { get; private set; }
        public int Right { get; private set; }
        public int Bottom { get; private set; }
        public bool IsEmpty { get; private set; }

        public static ChangedArea Empty => new() { IsEmpty = true };

        public static ChangedArea All(int width, int height) =>
            new() { Left = 0, Top = 0, Right = width - 1, Bottom = height - 1, IsEmpty = width <= 0 || height <= 0 };

        // Grows to hold the given rectangle (edges inclusive)
        public void Add(int left, int top, int right, int bottom)
        {
            if (right < left || bottom < top)
                return;
            if (IsEmpty)
            {
                (Left, Top, Right, Bottom, IsEmpty) = (left, top, right, bottom, false);
                return;
            }
            Left = Math.Min(Left, left);
            Top = Math.Min(Top, top);
            Right = Math.Max(Right, right);
            Bottom = Math.Max(Bottom, bottom);
        }

        public void Add(ChangedArea other)
        {
            if (!other.IsEmpty)
                Add(other.Left, other.Top, other.Right, other.Bottom);
        }

        // Cut to a screen of the given size; empty if nothing is left
        public readonly ChangedArea Within(int width, int height)
        {
            if (IsEmpty)
                return this;
            var area = Empty;
            area.Add(Math.Max(Left, 0), Math.Max(Top, 0), Math.Min(Right, width - 1), Math.Min(Bottom, height - 1));
            return area;
        }
    }
}
