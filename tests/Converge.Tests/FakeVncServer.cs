using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace Converge.Tests;

// What the client sent, as the fake server read it
internal abstract record ClientMessage;
internal sealed record ClientKey(bool Down, uint Key) : ClientMessage;
internal sealed record ClientPointer(byte Buttons, int X, int Y) : ClientMessage;
internal sealed record ClientCutText(string Text) : ClientMessage;
internal sealed record ClientDesktopSize(int Width, int Height) : ClientMessage;

// The pixel format the client asked for (SetPixelFormat)
internal sealed record ClientPixelFormat(int BitsPerPixel, int RedMax, int GreenMax, int BlueMax, int RedShift, int GreenShift, int BlueShift) : ClientMessage;

// The encodings the client asked for, in its order
internal sealed record ClientEncodings(int[] Ids) : ClientMessage;

// A VNC server on loopback for VncSession's tests (RFB 3.8). It offers no
// password, or the classic VNC password when Password is set, and a 32-bit RGB
// desktop. What the client sends is recorded; the tests send updates, pointer
// images, clipboard text and size changes, and close the connection, as a real
// server would. One client at a time; a reconnect is accepted as a new client.
// VeNCrypt and Apple's login have their own fake servers, which stop at the login.
internal sealed class FakeVncServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Task _accepting;
    private readonly SemaphoreSlim _write = new(1, 1);
    private Channel<ClientMessage> _messages = Channel.CreateUnbounded<ClientMessage>();
    private TcpClient? _client;
    private Stream? _stream;
    private TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FakeVncServer(int width = 64, int height = 48, bool password = false)
    {
        (Width, Height) = (width, height);
        UsesPassword = password;
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool UsesPassword { get; }

    // Refuse the next logins (the password is never checked otherwise)
    public bool RefuseLogin { get; set; }

    // Clients that got as far as the desktop
    public int Connections { get; private set; }

    // The next message from the client, which must be a T. Update requests and the
    // client's set-up messages are skipped: they come and go with the updates. So is
    // the encodings list, unless it is what the test waits for.
    public async Task<T> NextAsync<T>() where T : ClientMessage
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            var message = await _messages.Reader.ReadAsync(timeout.Token);
            if (message is ClientEncodings && typeof(T) != typeof(ClientEncodings))
                continue;
            return Assert.IsType<T>(message);
        }
    }

    // The client closed its connection
    public Task GoneAsync() => _gone.Task.WaitAsync(TimeSpan.FromSeconds(5));

    // The format the client asked for, once it has; until then the server's own
    // (32-bit, the colour as 0x00RRGGBB, little-endian)
    private volatile ClientPixelFormat? _format;

    // A rectangle of one colour, as Raw, in the client's format
    public Task SendUpdateAsync(int x, int y, int width, int height, uint rgb)
    {
        var format = _format;
        var bytes = format is null ? 4 : format.BitsPerPixel / 8;
        var pixel = format is null ? rgb : Pack(format, rgb);
        var message = new byte[4 + 12 + width * height * bytes];
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(2), 1);
        Rectangle(message.AsSpan(4), x, y, width, height, 0);
        for (var i = 16; i < message.Length; i += bytes)
        {
            if (bytes == 4)
                BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(i), pixel);
            else if (bytes == 2)
                BinaryPrimitives.WriteUInt16LittleEndian(message.AsSpan(i), (ushort)pixel);
            else
                message[i] = (byte)pixel;
        }
        return SendAsync(message);
    }

    private static uint Pack(ClientPixelFormat f, uint rgb)
    {
        uint Channel(uint value, int max, int shift) => (uint)Math.Round(value * max / 255.0) << shift;
        return Channel((rgb >> 16) & 0xFF, f.RedMax, f.RedShift) | Channel((rgb >> 8) & 0xFF, f.GreenMax, f.GreenShift) | Channel(rgb & 0xFF, f.BlueMax, f.BlueShift);
    }

    // ExtendedDesktopSize: the server can resize, and the desktop is this size
    public Task SendDesktopSizeAsync(int width, int height)
    {
        (Width, Height) = (width, height);
        var message = new byte[4 + 12 + 4 + 16];
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(2), 1);
        Rectangle(message.AsSpan(4), 0, 0, width, height, -308);
        message[16] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(28), (ushort)width);
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(30), (ushort)height);
        return SendAsync(message);
    }

    // A pointer image of one colour; mask has a bit per pixel, set where it shows
    public Task SendPointerAsync(int hotspotX, int hotspotY, int width, int height, uint rgb, byte[] mask)
    {
        var pixels = width * height * 4;
        var message = new byte[4 + 12 + pixels + mask.Length];
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(2), 1);
        Rectangle(message.AsSpan(4), hotspotX, hotspotY, width, height, -239);
        for (var i = 0; i < pixels; i += 4)
            BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(16 + i), rgb);
        mask.CopyTo(message, 16 + pixels);
        return SendAsync(message);
    }

    // The server's clipboard, classic (Latin-1)
    public Task SendCutTextAsync(string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        var message = new byte[8 + bytes.Length];
        message[0] = 3;
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(4), (uint)bytes.Length);
        bytes.CopyTo(message, 8);
        return SendAsync(message);
    }

    // A message type no server sends
    public Task SendNonsenseAsync() => SendAsync([200]);

    // The server ends the session cleanly, as when the user logs out: it stops
    // sending and the client sees the end of the stream
    public void CloseClient() => _client?.Client.Shutdown(SocketShutdown.Send);

    private static void Rectangle(Span<byte> at, int x, int y, int width, int height, int encoding)
    {
        BinaryPrimitives.WriteUInt16BigEndian(at, (ushort)x);
        BinaryPrimitives.WriteUInt16BigEndian(at[2..], (ushort)y);
        BinaryPrimitives.WriteUInt16BigEndian(at[4..], (ushort)width);
        BinaryPrimitives.WriteUInt16BigEndian(at[6..], (ushort)height);
        BinaryPrimitives.WriteInt32BigEndian(at[8..], encoding);
    }

    private async Task SendAsync(byte[] message)
    {
        await _write.WaitAsync();
        try
        {
            await _stream!.WriteAsync(message);
        }
        finally
        {
            _write.Release();
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                _client = client;
                _messages = Channel.CreateUnbounded<ClientMessage>();
                _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await ServeAsync(client.GetStream());
                _gone.TrySetResult();
                client.Dispose();
            }
        }
        catch (Exception)
        {
            // Stopped
        }
    }

    private async Task ServeAsync(Stream stream)
    {
        try
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes("RFB 003.008\n"));
            await ReadAsync(stream, 12);
            await stream.WriteAsync(new byte[] { 1, (byte)(UsesPassword ? 2 : 1) });
            await ReadAsync(stream, 1);
            if (UsesPassword)
            {
                await stream.WriteAsync(new byte[16]);
                await ReadAsync(stream, 16);
            }
            if (RefuseLogin)
            {
                var reason = Encoding.ASCII.GetBytes("Wrong password");
                var refusal = new byte[8 + reason.Length];
                BinaryPrimitives.WriteUInt32BigEndian(refusal, 1);
                BinaryPrimitives.WriteUInt32BigEndian(refusal.AsSpan(4), (uint)reason.Length);
                reason.CopyTo(refusal, 8);
                await stream.WriteAsync(refusal);
                return;
            }
            await stream.WriteAsync(new byte[4]);
            await ReadAsync(stream, 1);

            // 32 bits a pixel, 24 deep, little endian, true colour, 8 bits each of
            // red, green and blue shifted 16, 8 and 0
            var name = Encoding.UTF8.GetBytes("fake");
            var init = new byte[24 + name.Length];
            BinaryPrimitives.WriteUInt16BigEndian(init, (ushort)Width);
            BinaryPrimitives.WriteUInt16BigEndian(init.AsSpan(2), (ushort)Height);
            init[4] = 32;
            init[5] = 24;
            init[7] = 1;
            BinaryPrimitives.WriteUInt16BigEndian(init.AsSpan(8), 255);
            BinaryPrimitives.WriteUInt16BigEndian(init.AsSpan(10), 255);
            BinaryPrimitives.WriteUInt16BigEndian(init.AsSpan(12), 255);
            (init[14], init[15], init[16]) = (16, 8, 0);
            BinaryPrimitives.WriteUInt32BigEndian(init.AsSpan(20), (uint)name.Length);
            name.CopyTo(init, 24);
            _stream = stream;
            await stream.WriteAsync(init);
            Connections++;

            await ReadMessagesAsync(stream);
        }
        catch (Exception)
        {
            // The client hung up
        }
    }

    private async Task ReadMessagesAsync(Stream stream)
    {
        while (true)
        {
            var type = (await ReadAsync(stream, 1))[0];
            switch (type)
            {
                case 0: // SetPixelFormat
                    var pf = await ReadAsync(stream, 19);
                    var asked = new ClientPixelFormat(pf[3],
                        BinaryPrimitives.ReadUInt16BigEndian(pf.AsSpan(7)), BinaryPrimitives.ReadUInt16BigEndian(pf.AsSpan(9)), BinaryPrimitives.ReadUInt16BigEndian(pf.AsSpan(11)),
                        pf[13], pf[14], pf[15]);
                    _format = asked;
                    Record(asked);
                    break;
                case 2: // SetEncodings
                    var count = BinaryPrimitives.ReadUInt16BigEndian((await ReadAsync(stream, 3)).AsSpan(1));
                    var ids = await ReadAsync(stream, count * 4);
                    Record(new ClientEncodings(Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadInt32BigEndian(ids.AsSpan(i * 4))).ToArray()));
                    break;
                case 3: // FramebufferUpdateRequest
                    await ReadAsync(stream, 9);
                    break;
                case 4:
                    var key = await ReadAsync(stream, 7);
                    Record(new ClientKey(key[0] != 0, BinaryPrimitives.ReadUInt32BigEndian(key.AsSpan(3))));
                    break;
                case 5:
                    var pointer = await ReadAsync(stream, 5);
                    Record(new ClientPointer(pointer[0], BinaryPrimitives.ReadUInt16BigEndian(pointer.AsSpan(1)), BinaryPrimitives.ReadUInt16BigEndian(pointer.AsSpan(3))));
                    break;
                case 6:
                    var length = BinaryPrimitives.ReadInt32BigEndian((await ReadAsync(stream, 7)).AsSpan(3));
                    Record(new ClientCutText(Encoding.Latin1.GetString(await ReadAsync(stream, length))));
                    break;
                case 251: // SetDesktopSize
                    var size = await ReadAsync(stream, 7);
                    await ReadAsync(stream, size[5] * 16);
                    Record(new ClientDesktopSize(BinaryPrimitives.ReadUInt16BigEndian(size.AsSpan(1)), BinaryPrimitives.ReadUInt16BigEndian(size.AsSpan(3))));
                    break;
                default:
                    throw new InvalidDataException($"The fake server does not know client message {type}.");
            }
        }
    }

    private void Record(ClientMessage message) => _messages.Writer.TryWrite(message);

    private static async Task<byte[]> ReadAsync(Stream stream, int count)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer);
        return buffer;
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        _client?.Dispose();
        await Task.WhenAny(_accepting, Task.Delay(2000));
    }
}
