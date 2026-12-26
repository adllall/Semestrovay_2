using System.Security.Cryptography;
using Kotiki.Protocol;

namespace Kotiki.Server;

internal sealed class Room
{
    private readonly object gate = new();
    private readonly Game game = new();

    public object Status()
    {
        lock (gate)
            return new { game = "Зомби котята", phase = game.Phase.ToString(),
                connected = game.Players.Count(p => p.Peer is not null), seats = Game.Seats };
    }

    public bool Enter(Peer peer, Join join)
    {
        lock (gate)
        {
            if (join.ResumeToken is { } token)
            {
                var previous = game.Players.Find(p => p.Token == token);
                if (previous is null)
                {
                    peer.Send(MessageType.Error, new Notice("Сеанс истёк. Войдите заново."));
                    return false;
                }
                previous.Peer?.Stop();
                Attach(peer, previous, "возвращается в комнату.");
                return true;
            }

            var name = join.Nickname?.Trim();
            var email = join.Email?.Trim();
            if (name is null || name.Length is < 2 or > 20 || name.Any(char.IsControl))
            {
                peer.Send(MessageType.Error, new Notice("Введите ник длиной 2–20 символов."));
                return false;
            }
            if (!PlayerEmail.IsValid(email))
            {
                peer.Send(MessageType.Error, new Notice(PlayerEmail.InvalidMessage));
                return false;
            }
            if (game.Phase == RoomPhase.Playing || game.Players.Count == Game.Seats ||
                game.Players.Any(p => string.Equals(p.Nickname, name, StringComparison.OrdinalIgnoreCase)))
            {
                peer.Send(MessageType.Error, new Notice("Комната занята, партия уже идёт или ник используется."));
                return false;
            }

            var player = new Player(name, email, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
            game.Players.Add(player);
            Attach(peer, player, "подключается.");
            return true;
        }
    }

    private void Attach(Peer peer, Player player, string text)
    {
        player.Peer = peer;
        peer.Player = player;
        peer.Send(MessageType.Welcome, new Welcome(player.Id, player.Token));
        game.Log($"{player.Nickname} {text}");
        Broadcast();
    }

    public void Receive(Peer peer, Frame frame)
    {
        lock (gate)
        {
            if (peer.Player is not { } player || player.Peer != peer)
                return;

            switch (frame.Type)
            {
                case MessageType.Start:
                    frame.Read<Empty>();
                    if (!game.CanStart(player))
                    {
                        peer.Send(MessageType.Error, new Notice("Дождитесь четырёх игроков и начните партию из первого окна."));
                        return;
                    }
                    game.Start();
                    break;
                case MessageType.Action:
                    if (game.Apply(player, frame.Read<ActionRequest>()) is { } error)
                    {
                        peer.Send(MessageType.Error, new Notice(error));
                        return;
                    }
                    break;
                case MessageType.Ping:
                    frame.Read<Empty>();
                    peer.Send(MessageType.Pong, new Empty());
                    return;
                default:
                    peer.Send(MessageType.Error, new Notice("Тип сообщения недоступен в этом состоянии."));
                    return;
            }
            Broadcast();
        }
    }

    public void Disconnect(Peer peer, bool leave)
    {
        lock (gate)
        {
            if (peer.Player is not { } player || player.Peer != peer)
                return;
            player.Peer = null;
            if (game.Phase != RoomPhase.Playing)
                game.Players.Remove(player);
            else if (leave || game.Players.All(p => p.Peer is null))
                game.Abort();
            game.Log($"{player.Nickname} отключается.");
            Broadcast();
        }
    }

    // Called under the room lock. Each peer writes independently in FIFO order.
    private void Broadcast()
    {
        game.AdvanceRevision();
        foreach (var player in game.Players)
            player.Peer?.Send(MessageType.State, game.View(player));
    }
}
