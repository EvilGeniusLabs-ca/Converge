namespace Converge.Sessions
{
    // Whether this computer can decode H.264 for RDP's graphics pipeline, which is
    // what the pipeline's Auto setting goes by (Decisions.md: Graphics pipeline:
    // Auto, On, Off). Windows' own decoder, Media Foundation, lives in
    // msmpeg2vdec.dll; N editions leave it out unless the Media Feature Pack is
    // installed. Linux and macOS have none until OpenH264 is downloaded from Cisco.
    public static class H264Support
    {
        public static bool DecoderAvailable { get; } =
            OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.SystemDirectory, "msmpeg2vdec.dll"));
    }
}
