namespace Converge.Sessions
{
    // Stands in for a protocol that is not built yet: "connects" after a short
    // pause and shows what it would connect to. Lets tabs, Connect, Disconnect,
    // and Reconnect be built and tested before SSH, RDP, or VNC exist.
    public sealed class PlaceholderSession : Session
    {
        private readonly TimeSpan _connectDelay;

        public PlaceholderSession(Converge.Data.Connection connection, TimeSpan? connectDelay = null, Microsoft.Extensions.Logging.ILogger? logger = null)
            : base(connection, logger) => _connectDelay = connectDelay ?? TimeSpan.FromMilliseconds(400);

        public string Description =>
            $"{Connection.Protocol} to {Connection.Username}{(string.IsNullOrEmpty(Connection.Username) ? "" : "@")}{Connection.Host}:{Connection.Port}";

        protected override Task OnConnectAsync(CancellationToken cancellationToken) =>
            Task.Delay(_connectDelay, cancellationToken);

        protected override Task OnDisconnectAsync() => Task.CompletedTask;
    }
}
