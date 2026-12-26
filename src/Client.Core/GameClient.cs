using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using Kotiki.Protocol;

namespace Kotiki.Client;

public sealed class GameClient : IAsyncDisposable
{
    private readonly TcpClient socket;
    private readonly SslStream stream; // читаются и отправляются сообщения
    private readonly CancellationTokenSource stop = new(); 
    private readonly SemaphoreSlim sendGate = new(1, 1);
    private int disposing;
    public Welcome Identity { get; }

    private GameClient(TcpClient socket, SslStream stream, Welcome identity)
    {
        this.socket = socket;
        this.stream = stream;
        Identity = identity;
    }

    public static async Task<GameClient> ConnectAsync(string host, int port, string pin, Join profile,
        CancellationToken ct = default)
    {
        var hex = pin.Trim().Replace(":", "").Replace(" ", "");
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit))
            throw new ArgumentException("Отпечаток сервера должен содержать 64 шестнадцатеричных символа.");
        var expected = Convert.FromHexString(hex);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var tcp = new TcpClient { NoDelay = true };
        SslStream? tls = null;
        try
        {
            await tcp.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            tls = new SslStream(tcp.GetStream(), false, (_, cert, _, _) =>
                cert is not null && CryptographicOperations.FixedTimeEquals(
                    cert.GetCertHash(HashAlgorithmName.SHA256), expected));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, timeout.Token).ConfigureAwait(false);
            await Wire.WriteAsync(tls, MessageType.Join, profile, timeout.Token).ConfigureAwait(false);
            var reply = await Wire.ReadAsync(tls, timeout.Token).ConfigureAwait(false);
            return reply?.Type switch
            {
                MessageType.Welcome => new(tcp, tls, reply.Read<Welcome>()),
                MessageType.Error => throw new InvalidOperationException(reply.Read<Notice>().Text),
                _ => throw new IOException("Сервер закрыл подключение во время входа.")
            };
        }
        catch
        {
            tls?.Dispose();
            tcp.Dispose();
            throw;
        }
    }

    public async Task ListenAsync(Action<RoomView> onState, Action<string> onError)
    {
        var heartbeat = HeartbeatAsync();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                idle.CancelAfter(TimeSpan.FromSeconds(40));
                var frame = await Wire.ReadAsync(stream, idle.Token).ConfigureAwait(false)
                    ?? throw new IOException("Сервер закрыл соединение.");
                switch (frame.Type)
                {
                    case MessageType.State:
                        onState(frame.Read<RoomView>());
                        break;
                    case MessageType.Error:
                        onError(frame.Read<Notice>().Text);
                        break;
                    case MessageType.Pong:
                        break;
                    default:
                        throw new InvalidDataException("Неизвестный ответ сервера.");
                }
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await heartbeat.ConfigureAwait(false);
        }
    }

    public Task StartAsync() => SendAsync(MessageType.Start, new Empty());
    public Task ActAsync(long revision, int index) => SendAsync(MessageType.Action, new ActionRequest(revision, index));
    public Task LeaveAsync() => SendAsync(MessageType.Leave, new Empty());

    private async Task SendAsync<T>(MessageType type, T body)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await sendGate.WaitAsync(timeout.Token).ConfigureAwait(false);
        try { await Wire.WriteAsync(stream, type, body, timeout.Token).ConfigureAwait(false); }
        finally { sendGate.Release(); }
    }

    private async Task HeartbeatAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(12));
        try
        {
            while (await timer.WaitForNextTickAsync(stop.Token).ConfigureAwait(false))
                await SendAsync(MessageType.Ping, new Empty()).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            await stop.CancelAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync() // закрывает сетевое подключение
    {
        if (Interlocked.Exchange(ref disposing, 1) != 0)
            return;
        await stop.CancelAsync().ConfigureAwait(false);
        stream.Dispose();
        socket.Dispose();
    }
}
