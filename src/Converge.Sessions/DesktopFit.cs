namespace Converge.Sessions
{
    // Sizes for RDP servers that cannot resize the desktop or apply the display
    // scaling (Windows 7, xrdp before 0.10; Decisions.md: Old RDP servers). The
    // desktop opens at the tab's size before scaling - half the pixels each way at
    // 200% - and the picture is stretched back up to fill the tab, so text shows at
    // the size it would locally instead of tiny.
    public static class DesktopFit
    {
        // The desktop to ask such a server for: the view's physical size divided by
        // its scaling (percent), within what RDP accepts, width even
        public static (int Width, int Height) OpeningSize(int width, int height, int scale) =>
            (Math.Clamp(width * 100 / scale, 200, 8192) & ~1, Math.Clamp(height * 100 / scale, 200, 8192));

        // How much to stretch a picture to fit the view, both in physical pixels,
        // keeping its shape. Close to a whole number it is that number, so each
        // remote pixel becomes a clean block and text stays crisp; the view loses a
        // pixel or two at the edge at most.
        public static double Stretch(int viewWidth, int viewHeight, int pictureWidth, int pictureHeight)
        {
            if (viewWidth <= 0 || viewHeight <= 0 || pictureWidth <= 0 || pictureHeight <= 0)
                return 1;
            var fit = Math.Min((double)viewWidth / pictureWidth, (double)viewHeight / pictureHeight);
            var whole = Math.Round(fit);
            return whole >= 1 && Math.Abs(fit - whole) < 0.02 ? whole : fit;
        }

        public static bool IsWhole(double stretch) => stretch == Math.Round(stretch);
    }
}
