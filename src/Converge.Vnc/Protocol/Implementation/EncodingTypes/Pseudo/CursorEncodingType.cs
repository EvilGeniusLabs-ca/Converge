using System;
using System.IO;
using MarcusW.VncClient.Protocol.EncodingTypes;

namespace MarcusW.VncClient.Protocol.Implementation.EncodingTypes.Pseudo
{
    // Converge: the Cursor pseudo-encoding (RFB 7.8.1), not in MarcusW.VncClient.
    // A server that supports it stops drawing its pointer into the picture and
    // sends the pointer's image instead, so the client can show it as the local
    // pointer - it then moves with the mouse at once, with no round trip. The
    // rectangle's position is the hotspot, its size the image's. The image comes in
    // the connection's pixel format, followed by a bitmask of which pixels show.
    public class CursorEncodingType : PseudoEncodingType
    {
        private readonly RfbConnectionContext _context;
        private readonly ProtocolState _state;

        public override int Id => (int)WellKnownEncodingType.Cursor;

        public override string Name => "Cursor";

        public override bool GetsConfirmed => false;

        public CursorEncodingType(RfbConnectionContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _state = context.GetState<ProtocolState>();
        }

        public override void ReadPseudoEncoding(Stream transportStream, Rectangle rectangle)
        {
            var width = rectangle.Size.Width;
            var height = rectangle.Size.Height;
            var format = _state.RemoteFramebufferFormat;
            var bytesPerPixel = format.BytesPerPixel;
            var maskRowBytes = (width + 7) / 8;

            var pixels = new byte[width * height * bytesPerPixel];
            var mask = new byte[maskRowBytes * height];
            transportStream.ReadAll(pixels);
            transportStream.ReadAll(mask);

            // To RGBA, with the mask as alpha
            var rgba = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = y * width + x;
                    var value = Read(pixels.AsSpan(i * bytesPerPixel, bytesPerPixel), format.BigEndian);
                    var o = i * 4;
                    rgba[o] = Scale(value >> format.RedShift & format.RedMax, format.RedMax);
                    rgba[o + 1] = Scale(value >> format.GreenShift & format.GreenMax, format.GreenMax);
                    rgba[o + 2] = Scale(value >> format.BlueShift & format.BlueMax, format.BlueMax);
                    var shown = (mask[y * maskRowBytes + x / 8] & (0x80 >> (x % 8))) != 0;
                    rgba[o + 3] = shown ? (byte)255 : (byte)0;
                }
            }

            _context.Connection.OutputHandler?.HandleServerCursor(rectangle.Position, rectangle.Size, rgba);
        }

        private static uint Read(ReadOnlySpan<byte> bytes, bool bigEndian)
        {
            uint value = 0;
            for (var b = 0; b < bytes.Length; b++)
                value |= (uint)bytes[bigEndian ? bytes.Length - 1 - b : b] << (8 * b);
            return value;
        }

        private static byte Scale(uint component, ushort max) => max == 0 ? (byte)0 : (byte)(component * 255 / max);
    }
}
