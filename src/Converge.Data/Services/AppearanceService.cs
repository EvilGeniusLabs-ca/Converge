namespace Converge.Data.Services
{
    // A remote desktop's size in pixels; 0 x 0 fits the tab
    public readonly record struct DesktopSize(int Width, int Height)
    {
        public static readonly DesktopSize FitTab = new(0, 0);

        public bool FitsTab => Width <= 0 || Height <= 0;

        // The fixed sizes offered in the editor; any other is typed in (appearance.md)
        public static readonly IReadOnlyList<DesktopSize> Common =
        [
            new(1280, 720), new(1366, 768), new(1600, 900), new(1920, 1080), new(2560, 1440), new(3840, 2160),
        ];

        public override string ToString() => FitsTab ? "Fit the tab" : $"{Width} x {Height}";
    }

    // What applies to one session: the connection's own setting where it has one,
    // otherwise Converge's default (appearance.md)
    public sealed record Appearance(
        string? TerminalFont,
        double TerminalFontSize,
        int Scale,
        DesktopSize DesktopSize,
        int ColourDepth,
        int PictureQuality,
        bool GraphicsPipeline,
        bool PipelineIsAuto = false)
    {
        // Scale 0: follow the scaling of the monitor the session is on
        public const int Automatic = 0;
    }

    // The appearance and connection-quality rules. Settings live on each connection
    // (null = Converge's default); there are no global defaults to set (Richard,
    // 2026-10-08: the settings stay with the connections - Duplicate copies them).
    public static class AppearanceService
    {
        // Converge's defaults: today's behaviour before these settings existed
        public static readonly Appearance BuiltIn = new(
            TerminalFont: null,
            TerminalFontSize: 14,
            Scale: Appearance.Automatic,
            DesktopSize: DesktopSize.FitTab,
            ColourDepth: 32,
            PictureQuality: 100,
            // Auto, on a computer with no H.264 decoder; For resolves Auto
            GraphicsPipeline: false,
            PipelineIsAuto: true);

        // The steps scaling offers besides Automatic: the ones Windows accepts
        public static readonly IReadOnlyList<int> ScaleSteps = [100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500];

        // Colour depths each protocol offers, fewest bits first. The Mac's Screen
        // Sharing closes the connection when asked for 256 colours (Richard,
        // 2026-10-08), so the Mac is not offered it.
        public static IReadOnlyList<int> ColourDepthsFor(string protocol) => protocol.ToUpperInvariant() switch
        {
            "RDP" => [15, 16, 24, 32],
            "MAC" => [16, 32],
            "VNC" => [8, 16, 32],
            _ => []
        };

        // What applies to a session of this connection. The graphics pipeline's
        // Auto (no setting on the connection) turns it on when this computer has an
        // H.264 decoder: without H.264 the pipeline is a third less smooth than
        // RemoteFX (Decisions.md: Graphics pipeline: Auto, On, Off).
        public static Appearance For(Connection connection, bool h264Available) => new(
            connection.TerminalFont ?? BuiltIn.TerminalFont,
            connection.TerminalFontSize ?? BuiltIn.TerminalFontSize,
            connection.Scale ?? BuiltIn.Scale,
            connection.DesktopWidth is int width && connection.DesktopHeight is int height ? new DesktopSize(width, height) : BuiltIn.DesktopSize,
            connection.ColourDepth ?? BuiltIn.ColourDepth,
            connection.PictureQuality ?? BuiltIn.PictureQuality,
            connection.GraphicsPipeline ?? h264Available,
            connection.GraphicsPipeline is null);
    }
}
