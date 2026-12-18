using System;
using MarcusW.VncClient.Protocol.Implementation.MessageTypes.Outgoing;

namespace MarcusW.VncClient
{
    // Converge: the JPEG quality can change while connected (appearance.md: VNC
    // picture quality). The quality is a pseudo-encoding in the list the client sends
    // with SetEncodings, so a new quality is the list sent again.
    public partial class RfbConnection
    {
        private int? _jpegQualityLevel;

        // The JPEG quality asked for now, in percent: the connect parameter until
        // changed
        public int JpegQualityLevel => _jpegQualityLevel ?? Parameters.JpegQualityLevel;

        // Asks the server for a new JPEG quality. False when not connected; the new
        // quality is used from the next connect either way.
        public bool ChangeJpegQuality(int level)
        {
            _jpegQualityLevel = Math.Clamp(level, 0, 100);
            var context = _activeConnection;
            if (context?.MessageSender is null || context.SupportedEncodingTypes is null)
                return false;
            context.MessageSender.EnqueueMessage(new SetEncodingsMessage(context.SupportedEncodingTypes));
            return true;
        }
    }
}
