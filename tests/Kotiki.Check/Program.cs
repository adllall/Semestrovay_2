using System.Threading.Channels;
using Kotiki.Client;
using Kotiki.Protocol;

if (args.Length != 3)
    throw new ArgumentException("Usage: Kotiki.Check <TCP port> <pin file> <HTTP port>");
var port = int.Parse(args[0]);
var pin = (await File.ReadAllTextAsync(args[1])).Trim();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
var ct = timeout.Token;
var peers = new List<Probe>();
const string scoutCardName = "Подсмуртри грядущее (3x)";
const string rescueCardName = "Зомби-котёнок";
const string dangerCardName = "Взрывной котёнок";
var playableNames = Display.BoardGameCards.Select(card => card.Name).ToHashSet(StringComparer.Ordinal);
playableNames.Remove(dangerCardName);

await using (var written = new MemoryStream())
{
    await Wire.WriteAsync(written, MessageType.Join, new Join("Мира", "mira@example.test"), ct);
    await Wire.WriteAsync(written, MessageType.Ping, new Empty(), ct);
    using var fragmented = new FragmentedStream(written.ToArray());
    Check((await Wire.ReadAsync(fragmented, ct))?.Read<Join>().Nickname == "Мира", "fragmented UTF-8 frame");
    Check((await Wire.ReadAsync(fragmented, ct))?.Type == MessageType.Ping, "adjacent frames");
    Check(await Wire.ReadAsync(fragmented, ct) is null, "EOF");
}

try
{
    const string incompleteEmail = "game2@gmail.";
    Check(PlayerEmail.IsValid(PlayerEmail.Example) && PlayerEmail.IsValid("player+2@sub.example.test") &&
        !PlayerEmail.IsValid("game2@gmail"), "email format examples");
    var form = new Session(callback => callback());
    await form.ConnectAsync("127.0.0.1", args[0], pin, "EmailCheck", incompleteEmail);
    Check(!form.Connected && form.Status == PlayerEmail.InvalidMessage, "login form rejects a trailing dot");
    try
    {
        await using var unexpected = await GameClient.ConnectAsync("127.0.0.1", port, pin,
            new Join("EmailCheck", incompleteEmail), ct);
        throw new InvalidDataException("The server accepted an incomplete email.");
    }
    catch (InvalidOperationException error)
    {
        Check(error.Message == PlayerEmail.InvalidMessage, "server rejects a trailing dot");
    }

    for (var n = 0; n < 4; n++)
        peers.Add(await JoinAsync(new Join($"Pilot{n + 1}", $"p{n + 1}@example.test")));
    var views = await All(v => v.Players.Length == 4 && v.Players.All(p => p.Online));
    Check(views[0].CanStart && views.Skip(1).All(v => !v.CanStart), "host starts at four");
    using (var http = new HttpClient())
    {
        var json = await http.GetStringAsync($"http://127.0.0.1:{args[2]}/api/status", ct);
        using var data = System.Text.Json.JsonDocument.Parse(json);
        Check(data.RootElement.GetProperty("connected").GetInt32() == 4 && !json.Contains('@') &&
            data.RootElement.GetProperty("game").GetString() == "Зомби котята", "private HTTP status and title");
    }

    await peers[1].Client.StartAsync();
    await peers[1].Errors.Reader.ReadAsync(ct);
    await peers[0].Client.StartAsync();
    views = await All(v => v.Phase == RoomPhase.Playing);
    Check(views.All(v => v.Turn == peers[0].Client.Identity.PlayerId && v.Deck == 32 && v.Candles == 2 &&
        HasStartingHand(v) && v.Players.All(p => p.Cards == 8 && !p.AwaitingRescue)), "synchronized start and dealt hands");
    await peers[1].Client.ActAsync(views[1].Revision, 0);
    await peers[1].Errors.Reader.ReadAsync(ct);

    var oldRevision = views[0].Revision;
    var probeIndex = Array.FindIndex(views[0].Actions, a => a.Label.StartsWith(scoutCardName, StringComparison.Ordinal));
    if (probeIndex > 0)
    {
        await peers[0].Client.ActAsync(oldRevision, probeIndex);
        views = await All(v => v.Revision > oldRevision);
        Check(views[0].PrivateInfo is { } scan && scan.Count(c => c == '«') == 3 &&
            views.Skip(1).All(v => v.PrivateInfo is null), "private scan of three cards");
        Check(views[0].Actions.All(a => !a.Label.StartsWith(scoutCardName, StringComparison.Ordinal)) &&
            views[0].Candles == 1 && views[0].Hand.Sum(c => c.Count) == 7, "used card and candle spent");
        await peers[0].Client.ActAsync(oldRevision, 0);
        await peers[0].Errors.Reader.ReadAsync(ct);
    }

    var privateInfo = views[0].PrivateInfo;
    var saved = peers[3].Client.Identity;
    await peers[3].Client.DisposeAsync();
    var paused = await peers[0].WaitAsync(v => v.Players.Any(p => !p.Online), ct);
    Check(paused.Actions.Single().Group == "Прерванная партия", "pause on disconnect");
    peers[3] = await JoinAsync(new Join("", "", saved.ResumeToken));
    views = await All(v => v.Revision > paused.Revision && v.Players.All(p => p.Online));
    Check(peers[3].Client.Identity == saved && views[0].PrivateInfo == privateInfo && views[0].Players[3].Id == saved.PlayerId, "resume identity and turn");

    var curseSeen = false;
    var talismanUsed = false;
    var choseZombie = false;
    var shuffleSeen = false;
    var reviveSeen = false;
    for (var turns = 0; turns < 40 && views[0].Phase == RoomPhase.Playing; turns++)
    {
        var active = Array.FindIndex(views, v => v.Actions.Any(a => a.Group == "Добор"));
        Check(active >= 0 && views.Count(v => v.Actions.Any(a => a.Group == "Добор")) == 1, "one active player");
        var zombie = Array.FindIndex(views, v => v.Actions.Any(a => a.Group == "Зомби"));
        if (zombie >= 0)
        {
            var shuffleRevision = views[zombie].Revision;
            var deck = views[active].Deck;
            var cards = views[zombie].Hand.Sum(c => c.Count);
            Check(views[zombie].Actions[0].Label.StartsWith("Затасуй", StringComparison.Ordinal), "zombie shuffle card");
            await peers[zombie].Client.ActAsync(shuffleRevision, 0);
            views = await All(v => v.Revision > shuffleRevision);
            Check(views[active].Deck == deck && views[zombie].Hand.Sum(c => c.Count) == cards - 1 &&
                views.All(v => v.Actions.All(a => a.Group != "Зомби")), "one zombie shuffle per turn, deck size preserved");
            shuffleSeen = true;
        }
        var revision = views[active].Revision;
        var deckBeforeDraw = views[active].Deck;
        await peers[active].Client.ActAsync(revision, 0);
        views = await All(v => v.Revision > revision);
        var activeId = peers[active].Client.Identity.PlayerId;
        var draw = views[0].Events.Last(e => e.Effect == Effect.Draw);
        var curse = views[0].Discard == dangerCardName;
        Check(curse || (views[0].Discard is { } drawn && playableNames.Contains(drawn)), "drawn card belongs to the new deck");
        var pending = views[0].Players[active].AwaitingRescue;
        var returnedDanger = false;
        if (pending)
        {
            Check(views.All(v => v.Turn == activeId && v.Players[active].AwaitingRescue &&
                v.Players[active].Alive && v.Events.Any(e => e.Id > draw.Id && e.Effect == Effect.Hazard)),
                "explosion and pending choice are public");
            Check(views[active].Actions.Length >= 2 && views[active].Actions.All(a => a.Group == "Спасение") &&
                views.Where((_, index) => index != active).All(v => v.Actions.Length == 0),
                "only the exploding player chooses");
            var zombiesBeforeRescue = views[active].Players.Count(p => !p.Alive);
            var rescueCardCount = views[active].Hand.Where(c => c.Name == rescueCardName).Sum(c => c.Count);
            var rescue = zombiesBeforeRescue > 0 && !talismanUsed;
            revision = views[active].Revision;
            await peers[active].Client.ActAsync(revision, rescue ? 0 : views[active].Actions.Length - 1);
            views = await All(v => v.Revision > revision);
            Check(views.All(v => !v.Players[active].AwaitingRescue), "choice ends the explosion status");
            if (rescue)
            {
                Check(views.All(v => v.Players[active].Alive && v.Players[active].Lives == 1) &&
                    views[active].Candles == 0 &&
                    views[active].Hand.Where(c => c.Name == rescueCardName).Sum(c => c.Count) == rescueCardCount - 1,
                    "talisman preserves one life and costs all candles");
                talismanUsed = true;
                returnedDanger = true;
                Check(views.All(v => v.Players.Count(p => !p.Alive) == zombiesBeforeRescue - 1),
                    "Zombie Kitten revives the chosen player");
                reviveSeen = true;
            }
            else
            {
                Check(views.All(v => !v.Players[active].Alive) &&
                    views[active].Hand.Where(c => c.Name == rescueCardName).Sum(c => c.Count) == rescueCardCount,
                    "player chose to become a zombie");
                choseZombie = true;
            }
        }

        if (curse)
        {
            Check(pending || !views[0].Players[active].Alive, "curse forces a rescue choice or zombifies");
            curseSeen = true;
        }

        if (views[0].Phase == RoomPhase.Playing)
        {
            var next = (active + 1) % peers.Count;
            while (!views[0].Players[next].Alive)
                next = (next + 1) % peers.Count;
            Check(views.All(v => v.Turn == peers[next].Client.Identity.PlayerId) &&
                views[0].Players.Select(p => p.Id).SequenceEqual(peers.Select(p => p.Client.Identity.PlayerId)),
                "turn cycle follows seat order and skips zombies");
        }

        Check(views.All(v => v.Deck == deckBeforeDraw - (returnedDanger ? 0 : 1) && v.Turn == views[0].Turn &&
            v.Events.Any(e => e.Effect == Effect.Draw)), "synchronized turn, deck and draw animation event");
    }
    Check(views[0].Winner is not null && views.All(v => v.Winner == views[0].Winner &&
        v.Phase == RoomPhase.Finished && v.Events.Any(e => e.Effect == Effect.Victory)), "victory event");
    Check(views[0].Players.Any(p => p.Id == views[0].Winner && p.Alive) &&
        (views[0].Deck == 0 || views[0].Players.Count(p => p.Alive) == 1), "survival win condition");
    Check(curseSeen && choseZombie && talismanUsed && reviveSeen, "both rescue choices exercised");
    var finished = views[0].Revision;
    await peers[0].Client.StartAsync();
    views = await All(v => v.Revision > finished && v.Phase == RoomPhase.Playing);
    Check(views.All(v => v.Deck == 32 && v.Winner is null && HasStartingHand(v) &&
        v.Players.All(p => p.Lives == 3 && p.Cards == 8 && !p.AwaitingRescue)),
        "rematch");
    Console.WriteLine("PASS: framing, TLS, lobby, command validation, scan, resume, complete match, rematch, HTTP.");
    Console.WriteLine($"Observed with the shuffled deck: Explosion={curseSeen}, Decline={choseZombie}, Rescue={talismanUsed}, Shuffle={shuffleSeen}, Revival={reviveSeen}.");
}
finally
{
    foreach (var peer in peers)
        await peer.Client.DisposeAsync();
}

async Task<Probe> JoinAsync(Join profile) =>
    new(await GameClient.ConnectAsync("127.0.0.1", port, pin, profile, ct));

Task<RoomView[]> All(Func<RoomView, bool> match) =>
    Task.WhenAll(peers.Select(p => p.WaitAsync(match, ct)));

bool HasStartingHand(RoomView view) =>
    view.Hand.Sum(c => c.Count) == 8 && view.Hand.All(c => c.Description.Length > 0 && playableNames.Contains(c.Name)) &&
    view.Hand.Any(c => c.Name == rescueCardName && c.Count == 1);


static void Check(bool ok, string name)
{
    if (!ok)
        throw new InvalidOperationException("Failed: " + name);
}

sealed class FragmentedStream(byte[] bytes) : MemoryStream(bytes)
{
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        base.ReadAsync(buffer[..Math.Min(2, buffer.Length)], cancellationToken);
}

sealed class Probe
{
    private readonly Channel<RoomView> states = Channel.CreateUnbounded<RoomView>();
    public Channel<string> Errors { get; } = Channel.CreateUnbounded<string>();
    public GameClient Client { get; }

    public Probe(GameClient client)
    {
        Client = client;
        _ = ReceiveAsync();
    }

    private async Task ReceiveAsync()
    {
        try { await Client.ListenAsync(v => states.Writer.TryWrite(v), e => Errors.Writer.TryWrite(e)); }
        catch (Exception e)
        {
            states.Writer.TryComplete(e);
            Errors.Writer.TryComplete(e);
        }
    }

    public async Task<RoomView> WaitAsync(Func<RoomView, bool> match, CancellationToken ct)
    {
        while (true)
        {
            var view = await states.Reader.ReadAsync(ct);
            if (match(view))
                return view;
        }
    }
}
