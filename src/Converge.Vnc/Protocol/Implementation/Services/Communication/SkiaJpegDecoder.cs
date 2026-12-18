using System;
using System.Threading;
using MarcusW.VncClient.Protocol.Services;
using SkiaSharp;

namespace MarcusW.VncClient.Protocol.Implementation.Services.Communication
{
    // Converge: decodes the JPEG rectangles of the Tight encoding with SkiaSharp,
    // replacing MarcusW.VncClient's TurboJpegDecoder. TurboJPEG had to be installed
    // on the system separately; SkiaSharp ships with Avalonia for all five runtimes
    // (Decisions.md: VNC engine). Skia decodes JPEG with libjpeg-turbo itself.
    public sealed class SkiaJpegDecoder : IJpegDecoder
    {
        // Byte order in memory, as TurboJpegDecoder named them: RGBA and BGRA
        private static readonly PixelFormat RgbaCompatiblePixelFormat =
            new("JPEG Compatible RGBA", 32, 32, false, true, true, 255, 255, 255, 255, 0, 8, 16, 24);

        private static readonly PixelFormat BgraCompatiblePixelFormat =
            new("JPEG Compatible BGRA", 32, 32, false, true, true, 255, 255, 255, 255, 16, 8, 0, 24);

        public unsafe void DecodeJpegTo32Bit(Span<byte> jpegBuffer, Span<byte> pixelsBuffer, int expectedWidth, int expectedHeight, PixelFormat preferredPixelFormat,
            out PixelFormat usedPixelFormat, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Decode straight into the order the screen uses, so no conversion follows
            var colorType = SKColorType.Rgba8888;
            usedPixelFormat = RgbaCompatiblePixelFormat;
            if (BgraCompatiblePixelFormat.IsBinaryCompatibleTo(preferredPixelFormat))
            {
                colorType = SKColorType.Bgra8888;
                usedPixelFormat = BgraCompatiblePixelFormat;
            }

            fixed (byte* jpeg = jpegBuffer)
            fixed (byte* pixels = pixelsBuffer)
            {
                using var data = SKData.Create((IntPtr)jpeg, jpegBuffer.Length);
                using var codec = SKCodec.Create(data) ?? throw new RfbProtocolException("Decoding a JPEG image failed: not a JPEG image.");

                if (codec.Info.Width != expectedWidth || codec.Info.Height != expectedHeight)
                    throw new RfbProtocolException(
                        $"Cannot decode JPEG image because its size of {codec.Info.Width}x{codec.Info.Height} does not match the expected size {expectedWidth}x{expectedHeight}.");

                var stride = expectedWidth * 4;
                if (pixelsBuffer.Length < stride * expectedHeight)
                    throw new RfbProtocolException(
                        $"Cannot decode JPEG image ({expectedWidth}x{expectedHeight}) into a pixels buffer of {pixelsBuffer.Length} bytes.");

                var info = new SKImageInfo(expectedWidth, expectedHeight, colorType, SKAlphaType.Opaque);
                var result = codec.GetPixels(info, (IntPtr)pixels); // rows of info.RowBytes, the same as stride
                if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                    throw new RfbProtocolException($"Decoding a JPEG image failed: {result}.");
            }
        }

        public void Dispose()
        {
        }
    }
}
