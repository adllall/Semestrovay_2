using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using Kotiki.Protocol;

namespace Kotiki.Client;

// All callers and Changed subscribers run on the GUI synchronization context.
public sealed class Session(Action<Action> dispatch)
{
    private GameClient? client;
    private string? resumeToken;
    private string? endpoint;
    private bool connecting;
    private bool closing;
    private long? lastEvent;
    private int generation;
    private CancellationTokenSource? lifetime;
    public event Action? Changed;
    public event Action<GameEvent>? Animated;
    public RoomView? State { get; private set; }
    public Guid? PlayerId => client?.Identity.PlayerId;
    public bool Connected => client is not null;
    public bool Busy { get; private set; }
    public string Status { get; private set; } = "";
    public string Profile { get; private set; } = "";

    public async Task ConnectAsync(string host, string portText, string pin, string nickname, string email)
    {
        if (connecting || closing || Connected)
            return;
        email = email.Trim();
        if (!PlayerEmail.IsValid(email))
        {
            Status = PlayerEmail.InvalidMessage;
            Changed?.Invoke();
            return;
        }
        if (string.IsNullOrWhiteSpace(host) || !int.TryParse(portText, out var port) || port is < 1 or > 65535)
        {
            Status = "В настройках подключения требуется адрес и порт от 1 до 65535.";
            Changed?.Invoke();
            return;
        }
        host = host.Trim();
        connecting = Busy = true;
        var version = ++generation;
        lifetime?.Dispose();
        var connectionLifetime = lifetime = new CancellationTokenSource();
        var connectionToken = connectionLifetime.Token;
        Status = "Подключение…";
        Changed?.Invoke();
        try
        {
            if (string.IsNullOrWhiteSpace(pin))
                pin = await ReadLocalPinAsync(host, port, connectionToken);
            connectionToken.ThrowIfCancellationRequested();
            var identity = $"{host}|{port}|{pin.Trim()}|{nickname.Trim()}|{email}";
            if (endpoint != identity)
                resumeToken = null;
            endpoint = identity;

            var game = await GameClient.ConnectAsync(host, port, pin,
                new Join(nickname, email, resumeToken), connectionToken);
            if (version != generation)
            {
                await game.DisposeAsync();
                return;
            }
            client = game;
            resumeToken = game.Identity.ResumeToken;
            Profile = $"{nickname.Trim()}  ·  {email}";
            Status = "Подключено по TLS";
            lastEvent = null;
            _ = ObserveAsync(game, version);
        }
        catch (Exception error) when (IsConnectionError(error))
        {
            if (version == generation)
            {
                Status = Explain(error);
                if (error is InvalidOperationException && resumeToken is not null)
                    resumeToken = null;
            }
        }
        finally
        {
            if (version == generation)
            {
                connecting = Busy = false;
                Changed?.Invoke();
            }
        }
    }

    private static async Task<string> ReadLocalPinAsync(string host, int port, CancellationToken ct)
    {
        if (host != LocalServerEndpoint.Host && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Для подключения к удалённому серверу укажите KOTIKI_PIN в настройках запуска.");

        var path = LocalServerEndpoint.GetPinPath(port);
        try
        {
            return await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new IOException("Запустите локальный сервер и нажмите «Подключиться» ещё раз.", error);
        }
        catch (UnauthorizedAccessException error)
        {
            throw new IOException("Не удалось прочитать настройки локального сервера.", error);
        }
    }

    private async Task ObserveAsync(GameClient game, int version)
    {
        var status = "Соединение закрыто.";
        try
        {
            await game.ListenAsync(
                state => dispatch(() =>
                {
                    if (version == generation && client == game)
                        Accept(state);
                }),
                error => dispatch(() =>
                {
                    if (version == generation && client == game)
                    {
                        Status = error;
                        Busy = false;
                        Changed?.Invoke();
                    }
                })).ConfigureAwait(false);
        }
        catch (Exception error) when (IsConnectionError(error)) { status = Explain(error); }
        finally
        {
            await game.DisposeAsync().ConfigureAwait(false);
            dispatch(() =>
            {
                if (version != generation || client != game)
                    return;
                client = null;
                State = null;
                Busy = false;
                Status = status + " Нажмите «Подключиться», чтобы вернуться.";
                Changed?.Invoke();
            });
        }
    }

    private void Accept(RoomView view)
    {
        var previous = lastEvent;
        if (view.Events.Length > 0)
            lastEvent = view.Events[^1].Id;
        State = view;
        Busy = false;
        Status = "Подключено по TLS";
        Changed?.Invoke();
        if (previous is { } id)
            foreach (var entry in view.Events.Where(e => e.Id > id && e.Effect != Effect.None))
                Animated?.Invoke(entry);
    }

    public Task StartAsync() => SendAsync(game => game.StartAsync());
    public Task ActAsync(long revision, int index) => SendAsync(game => game.ActAsync(revision, index));

    private async Task SendAsync(Func<GameClient, Task> send)
    {
        if (Busy || closing || client is not { } game)
            return;
        Busy = true;
        Changed?.Invoke();
        try { await send(game); }
        catch (Exception error) when (IsConnectionError(error))
        {
            if (client == game)
            {
                Busy = false;
                Status = Explain(error);
                Changed?.Invoke();
            }
        }
    }

    public async Task DisconnectAsync(bool leave)
    {
        if (closing)
            return;
        closing = true;
        ++generation;
        lifetime?.Cancel();
        var previous = client;
        client = null;
        if (leave)
            resumeToken = null;
        if (previous is not null)
        {
            try { if (leave) await previous.LeaveAsync(); }
            catch (Exception error) when (IsConnectionError(error)) { }
            await previous.DisposeAsync();
        }
        State = null;
        closing = connecting = Busy = false;
        Status = "Отключено.";
        Changed?.Invoke();
    }

    private static bool IsConnectionError(Exception e) => e is IOException or SocketException or
        OperationCanceledException or AuthenticationException or ArgumentException or InvalidOperationException or JsonException;

    private static string Explain(Exception e) => e switch
    {
        AuthenticationException => "Не удалось подтвердить сертификат сервера. Проверьте настройки подключения.",
        SocketException => "Сервер недоступен. Проверьте, что он запущен.",
        OperationCanceledException => "Сервер не ответил вовремя.",
        JsonException => "Сервер прислал сообщение в неверном формате.",
        _ => e.Message
    };
}
