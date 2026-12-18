namespace MarcusW.VncClient.Protocol
{
    // Converge: the server offered VeNCrypt, but with no type Converge supports (for
    // example only TLSVnc, TigerVNC's default). Once VeNCrypt is chosen there is no
    // going back on the same connection, so the caller connects again with
    // ConnectParameters.AllowVeNCrypt off.
    public class VeNCryptUnusableException : HandshakeFailedException
    {
        public VeNCryptUnusableException(string message) : base(message) { }
    }
}
