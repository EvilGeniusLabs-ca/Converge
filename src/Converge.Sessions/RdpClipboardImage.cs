using System.Buffers.Binary;
using SkiaSharp;

namespace Converge.Sessions
{
    // Images on RDP's clipboard channel. Windows' own format is CF_DIB: a
    // BITMAPINFOHEADER and the pixels, rows bottom-up. Many programs also offer a
    // registered "PNG" format, which is preferred when the server has it. Locally
    // images travel as PNG.
    public static class RdpClipboardImage
    {
        public const uint Dib = 8;
        public const string PngName = "PNG";

        // The id Converge gives "PNG" in the formats it announces; registered formats
        // take ids from 0xC000 up and are matched by name
        public const uint LocalPngId = 0xC0FF;

        private const int InfoHeaderSize = 40;

        // A 32-bit, bottom-up CF_DIB of the image; null when it cannot be decoded
        public static byte[]? PngToDib(byte[] png)
        {
            using var decoded = Decode(png);
            if (decoded is null)
                return null;
            using var bgra = decoded.Copy(SKColorType.Bgra8888) ?? decoded;
            int width = bgra.Width, height = bgra.Height, stride = width * 4;

            var dib = new byte[InfoHeaderSize + stride * height];
            var header = dib.AsSpan();
            BinaryPrimitives.WriteInt32LittleEndian(header[0..], InfoHeaderSize);
            BinaryPrimitives.WriteInt32LittleEndian(header[4..], width);
            BinaryPrimitives.WriteInt32LittleEndian(header[8..], height); // positive: bottom-up
            BinaryPrimitives.WriteInt16LittleEndian(header[12..], 1);      // planes
            BinaryPrimitives.WriteInt16LittleEndian(header[14..], 32);     // bits per pixel
            BinaryPrimitives.WriteInt32LittleEndian(header[20..], stride * height);

            var pixels = bgra.GetPixelSpan();
            for (var y = 0; y < height; y++)
            {
                var source = pixels.Slice(y * bgra.RowBytes, stride);
                source.CopyTo(dib.AsSpan(InfoHeaderSize + (height - 1 - y) * stride, stride));
            }
            return dib;
        }

        // The image as PNG; null when the DIB is not one this understands
        public static byte[]? DibToPng(byte[] dib)
        {
            if (dib.Length < InfoHeaderSize)
                return null;
            var span = dib.AsSpan();
            var headerSize = BinaryPrimitives.ReadInt32LittleEndian(span);
            var width = BinaryPrimitives.ReadInt32LittleEndian(span[4..]);
            var rawHeight = BinaryPrimitives.ReadInt32LittleEndian(span[8..]);
            var bits = BinaryPrimitives.ReadInt16LittleEndian(span[14..]);
            var compression = BinaryPrimitives.ReadInt32LittleEndian(span[16..]);
            var colorsUsed = BinaryPrimitives.ReadInt32LittleEndian(span[32..]);
            var height = Math.Abs(rawHeight);
            if (headerSize < InfoHeaderSize || width <= 0 || height == 0 || width > 32768 || height > 32768)
                return null;

            // Where the pixels start: after the header, the three colour masks of a
            // BI_BITFIELDS image with the short header, and any colour table
            var masks = compression == 3 && headerSize == InfoHeaderSize ? 12 : 0;
            var palette = bits <= 8 ? (colorsUsed > 0 ? colorsUsed : 1 << bits) * 4 : 0;
            var offset = headerSize + masks + palette;

            // 24- and 32-bit uncompressed (or plain masks): read directly. Windows often
            // leaves the alpha of a 32-bit DIB at zero, which means opaque here.
            if ((bits == 32 || bits == 24) && (compression == 0 || compression == 3))
            {
                var bytesPerPixel = bits / 8;
                var stride = (width * bytesPerPixel + 3) & ~3;
                if (dib.Length < offset + stride * height)
                    return null;
                var rgba = new byte[width * height * 4];
                var anyAlpha = false;
                for (var y = 0; y < height; y++)
                {
                    var sourceRow = rawHeight > 0 ? height - 1 - y : y;
                    var row = span.Slice(offset + sourceRow * stride, stride);
                    for (var x = 0; x < width; x++)
                    {
                        var p = row.Slice(x * bytesPerPixel);
                        var o = (y * width + x) * 4;
                        rgba[o] = p[0];     // B
                        rgba[o + 1] = p[1]; // G
                        rgba[o + 2] = p[2]; // R
                        rgba[o + 3] = bytesPerPixel == 4 ? p[3] : (byte)255;
                        anyAlpha |= bytesPerPixel == 4 && p[3] != 0;
                    }
                }
                if (bytesPerPixel == 4 && !anyAlpha)
                {
                    for (var i = 3; i < rgba.Length; i += 4)
                        rgba[i] = 255;
                }
                using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
                rgba.CopyTo(bitmap.GetPixelSpan());
                return Encode(bitmap);
            }

            // Anything else: as a .bmp file, for Skia's own decoder
            var file = new byte[14 + dib.Length];
            file[0] = (byte)'B';
            file[1] = (byte)'M';
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), 14 + offset);
            dib.CopyTo(file, 14);
            using var other = Decode(file);
            return other is null ? null : Encode(other);
        }

        // Null for data no codec recognises; SKBitmap.Decode throws on it
        private static SKBitmap? Decode(byte[] data)
        {
            using var stream = new SKMemoryStream(data);
            using var codec = SKCodec.Create(stream);
            return codec is null ? null : SKBitmap.Decode(codec);
        }

        private static byte[] Encode(SKBitmap bitmap)
        {
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
    }
}
