using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Channels;
using Kotiki.Protocol;

namespace Kotiki.Server;

internal sealed class Peer(TcpClient socket, CancellationToken hostToken)
{
    private readonly CancellationTokenSource stopped = CancellationTokenSource.CreateLinkedTokenSource(hostToken);
    private readonly Channel<(MessageType Type, object Body)> outgoing =
        Channel.CreateBounded<(MessageType, object)>(new BoundedChannelOptions(32) { SingleReader = true });
    public Player? Player { get; set; }

    public void Send(MessageType type, object body)
    {
        if (!outgoing.Writer.TryWrite((type, body)))
            Stop();
    }

    public void Stop() => stopped.Cancel();

    public async Task RunAsync(Room room, X509Certificate2 certificate, ILogger logger)
    {
        using (socket)
        {
            using var stream = new SslStream(socket.GetStream());
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(stopped.Token);
            handshake.CancelAfter(TimeSpan.FromSeconds(10));
            Task? writer = null;
            var leave = false;
            try
            {
                await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                }, handshake.Token);

                var frame = await Wire.ReadAsync(stream, handshake.Token);
                if (frame is null || frame.Type != MessageType.Join)
                    return;

                writer = WriteAsync(stream);
                if (!room.Enter(this, frame.Read<Join>()))
                    return;

                while (!stopped.IsCancellationRequested)
                {
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(stopped.Token);
                    idle.CancelAfter(TimeSpan.FromSeconds(55));
                    frame = await Wire.ReadAsync(stream, idle.Token);
                    if (frame is null)
                        break;
                    if (frame.Type == MessageType.Leave)
                    {
                        frame.Read<Empty>();
                        leave = true;
                        break;
                    }
                    room.Receive(this, frame);
                }
            }
            catch (Exception e) when (e is IOException or AuthenticationException or OperationCanceledException or JsonException)
            {
                logger.LogDebug(e, "TCP-сеанс закрыт.");
            }
            finally
            {
                room.Disconnect(this, leave);
                outgoing.Writer.TryComplete();
                if (writer is not null)
                    await writer;
                stopped.Dispose();
            }
        }
    }

    private async Task WriteAsync(Stream stream)
    {
        try
        {
            await foreach (var message in outgoing.Reader.ReadAllAsync(stopped.Token))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopped.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await Wire.WriteAsync(stream, message.Type, message.Body, timeout.Token);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            Stop();
        }
    }
}

internal sealed class SocketServer(Room room, X509Certificate2 certificate, IConfiguration config,
    ILogger<SocketServer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var port = config.GetValue("tcp-port", LocalServerEndpoint.Port);
        var ip = config.GetValue("lan", false) ? IPAddress.Any : IPAddress.Loopback;
        var listener = new TcpListener(ip, port);
        var active = new HashSet<Task>();
        listener.Start(32);
        port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            var pin = certificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
            logger.LogInformation("Игровой TCP {Address}:{Port}. SHA-256: {Pin}", ip, port, pin);
            if (config["pin-file"] is { } path)
                await File.WriteAllTextAsync(path, pin, stoppingToken);
            else if (IPAddress.IsLoopback(ip))
                await PublishLocalPinAsync(port, pin, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var socket = await listener.AcceptTcpClientAsync(stoppingToken);
                active.RemoveWhere(task => task.IsCompleted);
                if (active.Count >= 24)
                {
                    socket.Dispose();
                    continue;
                }
                socket.NoDelay = true;
                active.Add(ServeAsync(socket, stoppingToken));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            listener.Stop();
            await Task.WhenAll(active);
        }
    }

    private async Task PublishLocalPinAsync(int port, string pin, CancellationToken ct)
    {
        try
        {
            var path = LocalServerEndpoint.GetPinPath(port);
            var pendingPath = path + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(pendingPath, pin, ct);
            File.Move(pendingPath, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(error, "Не удалось сохранить настройки локального подключения.");
        }
    }

    private async Task ServeAsync(TcpClient socket, CancellationToken ct)
    {
        try { await new Peer(socket, ct).RunAsync(room, certificate, logger); }
        catch (Exception error) { logger.LogError(error, "Ошибка обработки TCP-сеанса."); }
    }
}
