using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kotiki.Protocol;

public enum MessageType : byte { Join = 1, Welcome, Start, Action, State, Error, Ping, Pong, Leave }
public enum RoomPhase { Lobby, Playing, Finished } // фаза партии
public enum Effect { None, Draw, Hazard, Recovery, Echo, Victory, Play } // добор или взрыв

public sealed record Join(string Nickname, string Email, string? ResumeToken = null); // поля данных
public sealed record Welcome(Guid PlayerId, string ResumeToken);
public sealed record ActionRequest(long Revision, int Index); 
public sealed record Notice(string Text);
public sealed record Empty;
public sealed record PlayerView(Guid Id, string Nickname, bool Online, bool Alive, int Lives, int Cards, bool AwaitingRescue);
public sealed record CardView(string Name, string Description, int Count);
public sealed record Choice(string Group, string Label);
public sealed record GameEvent(long Id, string Text, Effect Effect);
public sealed record RoomView(long Revision, RoomPhase Phase, bool CanStart, Guid? Turn,
    Guid? Winner, int Deck, string? Discard, string Prompt, string? PrivateInfo, int Candles,
    PlayerView[] Players, CardView[] Hand, Choice[] Actions, GameEvent[] Events);

public sealed record Frame(MessageType Type, ReadOnlyMemory<byte> Payload)
{
    public T Read<T>() => JsonSerializer.Deserialize<T>(Payload.Span, Wire.Json)
        ?? throw new JsonException("Expected an object.");
}

public static class Wire
{
    public const byte Version = 3;
    public const int MaxPayload = 64 * 1024;
    private const int HeaderSize = 8;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 16,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static async ValueTask<Frame?> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[HeaderSize];
        if (await stream.ReadAsync(header.AsMemory(0, 1), ct) == 0)
            return null;

        await stream.ReadExactlyAsync(header.AsMemory(1), ct);
        var type = (MessageType)header[3];
        var size = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
        if (header[0] != 'Z' || header[1] != 'K' || header[2] != Version ||
            !Enum.IsDefined(type) || size is < 2 or > MaxPayload)
            throw new InvalidDataException("Invalid ZK frame header.");

        var body = new byte[size];
        await stream.ReadExactlyAsync(body, ct);
        return new Frame(type, body);
    }

    public static ValueTask WriteAsync<T>(Stream stream, MessageType type, T body, CancellationToken ct)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(body, Json);
        if (payload.Length > MaxPayload)
            throw new InvalidDataException("ZK frame is too large.");

        var packet = new byte[HeaderSize + payload.Length];
        packet[0] = (byte)'Z';
        packet[1] = (byte)'K';
        packet[2] = Version;
        packet[3] = (byte)type;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(4), payload.Length);
        payload.CopyTo(packet.AsSpan(HeaderSize));
        return stream.WriteAsync(packet, ct);
    }
}
