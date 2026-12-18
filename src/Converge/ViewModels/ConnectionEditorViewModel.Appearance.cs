using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Converge.Data;
using Converge.Data.Services;
using Converge.Sessions;

namespace Converge.ViewModels;

// One entry in a drop-down: what it says, and the value it stands for (null for
// "Default", which clears the connection's own setting)
public sealed record Choice(string Label, object? Value)
{
    public override string ToString() => Label;
}

// The editor's "Display and quality" section (appearance.md, step 6): each setting
// the connection can override, for the protocol chosen. "Default (...)" says what
// the default is now and leaves the setting to it.
public partial class ConnectionEditorViewModel
{
    private IReadOnlyList<string> _fonts = [];

    // Custom desktop size: chosen from the list, then typed in
    private static readonly DesktopSize CustomSize = new(-1, -1);

    // The fixed-width fonts installed (DialogService); none listed unless given
    public void UseFonts(IReadOnlyList<string> fixedWidthFonts)
    {
        _fonts = fixedWidthFonts;
        if (Connection.DesktopWidth is int width && Connection.DesktopHeight is int height
            && !new DesktopSize(width, height).FitsTab && !DesktopSize.Common.Contains(new DesktopSize(width, height)))
            _customSize = true;
        RaiseAppearanceChanged();
    }

    // Converge's defaults: there are no global defaults to set (appearance.md)
    private static Appearance Defaults => AppearanceService.BuiltIn;

    public bool ShowSshAppearance => Protocol == "SSH";
    public bool ShowRdpAppearance => Protocol == "RDP";
    public bool ShowVncAppearance => Protocol == "VNC";
    public bool ShowMacAppearance => Protocol == "Mac";
    // Desktop size and scaling: RDP, and VNC servers that can resize - not the Mac
    public bool ShowSizeAndScale => Protocol is "RDP" or "VNC";
    public bool ShowColourAndQuality => Protocol is "VNC" or "Mac";

    // SSH

    public IReadOnlyList<Choice> FontChoices
    {
        get
        {
            var choices = new List<Choice> { new($"Default ({Defaults.TerminalFont ?? "Cascadia Mono, or the nearest fixed-width font"})", null) };
            var fonts = _fonts.ToList();
            if (Connection.TerminalFont is { } own && !fonts.Contains(own))
                fonts.Insert(0, own);
            choices.AddRange(fonts.Select(f => new Choice(f, f)));
            return choices;
        }
    }

    public Choice? SelectedFont
    {
        get => FontChoices.FirstOrDefault(c => Equals(c.Value, Connection.TerminalFont));
        set => SetAppearance(() => Connection.TerminalFont = value?.Value as string);
    }

    private static readonly double[] FontSizes = [8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 40, 48];

    public IReadOnlyList<Choice> FontSizeChoices
    {
        get
        {
            var sizes = FontSizes.ToList();
            if (Connection.TerminalFontSize is double own && !sizes.Contains(own))
                sizes.Add(own);
            return [new($"Default ({Points(Defaults.TerminalFontSize)})", null), .. sizes.Order().Select(s => new Choice(Points(s), s))];
        }
    }

    public Choice? SelectedFontSize
    {
        get => FontSizeChoices.FirstOrDefault(c => Equals(c.Value, Connection.TerminalFontSize));
        set => SetAppearance(() => Connection.TerminalFontSize = value?.Value as double?);
    }

    private static string Points(double size) => $"{size.ToString("0.#", CultureInfo.InvariantCulture)} pt";

    // RDP and VNC

    public IReadOnlyList<Choice> ScaleChoices =>
    [
        new($"Default ({ScaleLabel(Defaults.Scale)})", null),
        new(ScaleLabel(Appearance.Automatic), Appearance.Automatic),
        .. AppearanceService.ScaleSteps.Select(s => new Choice(ScaleLabel(s), s)),
    ];

    public Choice? SelectedScale
    {
        get => ScaleChoices.FirstOrDefault(c => Equals(c.Value, Connection.Scale));
        set => SetAppearance(() => Connection.Scale = value?.Value as int?);
    }

    private string ScaleLabel(int scale) => scale == Appearance.Automatic
        ? (Protocol == "RDP" ? "Automatic (this monitor's scaling)" : "Automatic (one to one)")
        : $"{scale}%";

    public IReadOnlyList<Choice> DesktopSizeChoices =>
    [
        new($"Default ({Defaults.DesktopSize})", null),
        new(DesktopSize.FitTab.ToString(), DesktopSize.FitTab),
        .. DesktopSize.Common.Select(s => new Choice(s.ToString(), s)),
        new("Custom...", CustomSize),
    ];

    private bool _customSize;

    public Choice? SelectedDesktopSize
    {
        get
        {
            if (_customSize)
                return DesktopSizeChoices[^1];
            var current = Connection.DesktopWidth is int width && Connection.DesktopHeight is int height ? new DesktopSize(width, height) : (DesktopSize?)null;
            if (current is { FitsTab: true })
                current = DesktopSize.FitTab;
            return DesktopSizeChoices.FirstOrDefault(c => Equals(c.Value, current));
        }
        set => SetAppearance(() =>
        {
            _customSize = value?.Value is DesktopSize size && size == CustomSize;
            if (_customSize)
            {
                // Typed in below; starts from the size it had, or a common one
                if (Connection.DesktopWidth is not > 0 || Connection.DesktopHeight is not > 0)
                    (Connection.DesktopWidth, Connection.DesktopHeight) = (1920, 1080);
            }
            else if (value?.Value is DesktopSize chosen)
                (Connection.DesktopWidth, Connection.DesktopHeight) = (chosen.Width, chosen.Height);
            else
                (Connection.DesktopWidth, Connection.DesktopHeight) = (null, null);
        });
    }

    public bool IsCustomSize => _customSize;

    // Custom width and height, in pixels; the remote desktop takes 200 to 8192
    public int? CustomWidth
    {
        get => Connection.DesktopWidth;
        set => SetAppearance(() => Connection.DesktopWidth = value is int width ? Math.Clamp(width, 200, 8192) : null);
    }

    public int? CustomHeight
    {
        get => Connection.DesktopHeight;
        set => SetAppearance(() => Connection.DesktopHeight = value is int height ? Math.Clamp(height, 200, 8192) : null);
    }

    public IReadOnlyList<Choice> ColourChoices =>
    [
        new($"Default ({ColourLabel(Defaults.ColourDepth)})", null),
        .. AppearanceService.ColourDepthsFor(Protocol).Reverse().Select(d => new Choice(ColourLabel(d), d)),
    ];

    public Choice? SelectedColour
    {
        get => ColourChoices.FirstOrDefault(c => Equals(c.Value, Connection.ColourDepth));
        set => SetAppearance(() => Connection.ColourDepth = value?.Value as int?);
    }

    // RDP in mstsc's words; VNC's three
    private string ColourLabel(int depth) => (Protocol, depth) switch
    {
        ("RDP", 15) => "High Color (15 bit)",
        ("RDP", 16) => "High Color (16 bit)",
        ("RDP", 24) => "True Color (24 bit)",
        ("RDP", _) => "Highest Quality (32 bit)",
        (_, 8) => "256 colours",
        (_, 16) => "16-bit colour",
        _ => "Full colour",
    };

    private static readonly (string Label, int Quality)[] Qualities =
        [("Best", 100), ("High", 80), ("Medium", 60), ("Low", 40), ("Lowest", 20)];

    public IReadOnlyList<Choice> QualityChoices =>
    [
        new($"Default ({QualityLabel(Defaults.PictureQuality)})", null),
        .. Qualities.Select(q => new Choice(q.Label, q.Quality)),
    ];

    public Choice? SelectedQuality
    {
        get => QualityChoices.FirstOrDefault(c => Equals(c.Value, Connection.PictureQuality));
        set => SetAppearance(() => Connection.PictureQuality = value?.Value as int?);
    }

    private static string QualityLabel(int quality) =>
        Qualities.FirstOrDefault(q => q.Quality == quality).Label ?? $"{quality}%";

    public IReadOnlyList<Choice> PipelineChoices =>
    [
        // Auto says what it chooses on this computer (Provide context)
        new(H264Support.DecoderAvailable ? "Auto (On: this computer decodes H.264)" : "Auto (Off: no H.264 decoder on this computer)", null),
        new("On", true),
        new("Off", false),
    ];

    public Choice? SelectedPipeline
    {
        get => PipelineChoices.FirstOrDefault(c => Equals(c.Value, Connection.GraphicsPipeline));
        set => SetAppearance(() => Connection.GraphicsPipeline = value?.Value as bool?);
    }

    // Said where a setting cannot do what it says (Provide context: a disabled or
    // missing control says why)
    public bool ShowRdpScalingNote => ShowRdpAppearance && Connection.RdpFixedDesktop;

    public string RdpScalingNote =>
        "This server cannot resize its desktop or apply scaling (an older Windows or xrdp). A desktop size takes effect when the session reconnects; scaling does not apply.";

    public string VncSizeNote =>
        "Desktop size and scaling work only on servers that can resize, such as TigerVNC; others keep their own size.";

    public string MacSizeNote =>
        "The Mac sets its own screen size and scaling: on the Mac, System Settings --> Displays.";

    // A pick changes only the selections: announcing the lists again would make a
    // drop-down drop its selection, which would clear the setting just made
    private void SetAppearance(Action change)
    {
        change();
        foreach (var name in Selections)
            OnPropertyChanged(name);
    }

    // The protocol changed (or the editor opened): the lists, their "Default"
    // labels, and which settings show
    private void RaiseAppearanceChanged()
    {
        foreach (var name in Sections.Concat(Lists).Concat(Selections))
            OnPropertyChanged(name);
    }

    private static readonly string[] Sections =
    [
        nameof(ShowSshAppearance), nameof(ShowRdpAppearance), nameof(ShowVncAppearance), nameof(ShowMacAppearance),
        nameof(ShowSizeAndScale), nameof(ShowColourAndQuality), nameof(ShowRdpScalingNote),
    ];

    private static readonly string[] Lists =
    [
        nameof(FontChoices), nameof(FontSizeChoices), nameof(ScaleChoices), nameof(DesktopSizeChoices),
        nameof(ColourChoices), nameof(QualityChoices), nameof(PipelineChoices),
    ];

    private static readonly string[] Selections =
    [
        nameof(SelectedFont), nameof(SelectedFontSize), nameof(SelectedScale), nameof(SelectedDesktopSize),
        nameof(IsCustomSize), nameof(CustomWidth), nameof(CustomHeight),
        nameof(SelectedColour), nameof(SelectedQuality), nameof(SelectedPipeline),
    ];
}
