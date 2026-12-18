using System;
using System.Buffers.Binary;
using System.Threading;
using MarcusW.VncClient.Protocol.MessageTypes;

namespace MarcusW.VncClient.Protocol.Implementation.MessageTypes.Outgoing
{
    // Converge: SetPixelFormat (RFB 7.5.1), which the library declared but never
    // implemented - the client asks the server to send pixels in this format, for
    // VNC colour depth (appearance.md: 256 colours, 16-bit). Sent before the first
    // update request only: an update already on its way would arrive in the old
    // format, so a change while connected is a reconnect.
    public class SetPixelFormatMessageType : IOutgoingMessageType
    {
        public byte Id => (byte)WellKnownOutgoingMessageType.SetPixelFormat;

        public string Name => "SetPixelFormat";

        public bool IsStandardMessageType => true;

        public void WriteToTransport(IOutgoingMessage<IOutgoingMessageType> message, ITransport transport, CancellationToken cancellationToken = default)
        {
            if (message is not SetPixelFormatMessage setPixelFormat)
                throw new ArgumentException($"Message is no {nameof(SetPixelFormatMessage)}.", nameof(message));
            cancellationToken.ThrowIfCancellationRequested();

            var format = setPixelFormat.PixelFormat;
            Span<byte> buffer = stackalloc byte[20];
            buffer.Clear();
            buffer[0] = Id;
            // Bytes 1 to 3 are padding; then the 16-byte PIXEL_FORMAT
            buffer[4] = format.BitsPerPixel;
            buffer[5] = format.Depth;
            buffer[6] = (byte)(format.BigEndian ? 1 : 0);
            buffer[7] = (byte)(format.TrueColor ? 1 : 0);
            BinaryPrimitives.WriteUInt16BigEndian(buffer[8..], format.RedMax);
            BinaryPrimitives.WriteUInt16BigEndian(buffer[10..], format.GreenMax);
            BinaryPrimitives.WriteUInt16BigEndian(buffer[12..], format.BlueMax);
            buffer[14] = format.RedShift;
            buffer[15] = format.GreenShift;
            buffer[16] = format.BlueShift;
            transport.Stream.Write(buffer);
        }
    }

    public class SetPixelFormatMessage : IOutgoingMessage<SetPixelFormatMessageType>
    {
        public PixelFormat PixelFormat { get; }

        public SetPixelFormatMessage(PixelFormat pixelFormat) => PixelFormat = pixelFormat;

        public string? GetParametersOverview() => $"PixelFormat: {PixelFormat}";
    }
}
