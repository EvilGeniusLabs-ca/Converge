using System;
using System.Buffers.Binary;
using System.Threading;
using MarcusW.VncClient.Protocol.MessageTypes;

namespace MarcusW.VncClient.Protocol.Implementation.MessageTypes.Outgoing
{
    /// <summary>
    /// A message type for sending <see cref="ClientCutTextMessage"/>s (Converge: the local
    /// clipboard's text, for the server's clipboard).
    /// </summary>
    public class ClientCutTextMessageType : IOutgoingMessageType
    {
        /// <inheritdoc />
        public byte Id => (byte)WellKnownOutgoingMessageType.ClientCutText;

        /// <inheritdoc />
        public string Name => "ClientCutText";

        /// <inheritdoc />
        public bool IsStandardMessageType => true;

        /// <inheritdoc />
        public void WriteToTransport(IOutgoingMessage<IOutgoingMessageType> message, ITransport transport, CancellationToken cancellationToken = default)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));
            if (transport == null)
                throw new ArgumentNullException(nameof(transport));
            if (!(message is ClientCutTextMessage cutTextMessage))
                throw new ArgumentException($"Message is no {nameof(ClientCutTextMessage)}.", nameof(message));

            cancellationToken.ThrowIfCancellationRequested();

            byte[] text = ClientCutTextMessage.Encode(cutTextMessage.Text);
            var buffer = new byte[8 + text.Length];

            // Message type, then three bytes padding
            buffer[0] = Id;

            // Length and the text itself
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(4), (uint)text.Length);
            text.CopyTo(buffer, 8);

            transport.Stream.Write(buffer);
        }
    }

    /// <summary>
    /// A message for giving the server the client's clipboard text.
    /// </summary>
    public class ClientCutTextMessage : IOutgoingMessage<ClientCutTextMessageType>
    {
        /// <summary>
        /// Gets the clipboard text.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientCutTextMessage"/>.
        /// </summary>
        public ClientCutTextMessage(string text)
        {
            Text = text ?? string.Empty;
        }

        /// <summary>
        /// The classic clipboard carries Latin-1 (ISO-8859-1) with LF line ends. Characters
        /// outside Latin-1 become '?'.
        /// </summary>
        public static byte[] Encode(string text)
        {
            string lf = text.Replace("\r\n", "\n");
            var bytes = new byte[lf.Length];
            for (var i = 0; i < lf.Length; i++)
                bytes[i] = lf[i] <= 0xFF ? (byte)lf[i] : (byte)'?';
            return bytes;
        }

        /// <inheritdoc />
        public string? GetParametersOverview() => $"Length: {Text.Length}";
    }
}
