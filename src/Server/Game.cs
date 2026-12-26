using Kotiki.Protocol;

namespace Kotiki.Server;

internal enum Move
{
    Draw, Rescue, BecomeZombie, Attack, Nope, Watch, Skip, MegaSkip, Scout, Shuffle, Feed,
    Clone, GraveRobber, Favor, GiveFavor, Dig, TakeSecond, GraveAttack, CatPair, Abandon
}

internal sealed record Offer(Move Move, Choice Choice, LootCard? Card = null, Player? Target = null,
    LootCard? Copied = null, Card? Gift = null);

internal sealed record FavorRequest(Player Requester, Player Target);

internal sealed class Game
{
    public const int Seats = 4;
    private readonly SessionContext session = new();
    private readonly InitService initService = new();
    private readonly List<GameEvent> events = [];
    private int turn; //индекс текущего игрока
    private int turnsLeft; // число его оставшихся ходов
    private long eventId; // номер для новых событий
    private string? lastCard;
    private string? privateInfo;
    private Player? winner;
    private bool zombieShuffled;
    private bool choosingDepth; // выбор верхней карты или второй
    private Box? pendingExplosion; // решение после призыва
    private FavorRequest? pendingFavor;
    private LootCard? lastPlayed; // последняя сыгранная карта
    private Box? lastSavedBomb; // копия опасной карты которую вернули
    private Player? lastRescuer; // и игрок этот |

    public List<Player> Players => session.Players;
    public RoomPhase Phase { get; private set; }
    public long Revision { get; private set; }
    public bool Paused => Phase == RoomPhase.Playing && Players.Any(player => player.Peer is null);

    public bool CanStart(Player player) => Phase != RoomPhase.Playing && Players.Count == Seats && // начать партию
        Players.All(p => p.Peer is not null) && Players[0] == player;

    public void Start()
    {
        initService.Generate(session);
        foreach (var player in Players)
        {
            player.Lives = 3;
            player.Candles = 2;
            player.Maneuvers.Clear();
        }

        turn = 0;
        turnsLeft = 1;
        lastCard = null;
        lastPlayed = null;
        lastSavedBomb = null;
        lastRescuer = null;
        privateInfo = null;
        winner = null;
        zombieShuffled = false;
        choosingDepth = false;
        pendingExplosion = null;
        pendingFavor = null;
        Phase = RoomPhase.Playing;
        events.Clear();
        Log($"Партия началась. Ходит {Players[0].Nickname}.");
    }

    private Offer[] Choices(Player player) // для добора
    {
        if (Paused)
            return [new(Move.Abandon, new("Прерванная партия", "Завершить партию без победителя"))];
        if (Phase != RoomPhase.Playing)
            return [];

        var current = Players[turn];
        if (pendingExplosion is not null)
            return player == current ? RescueChoices() : [];
        if (pendingFavor is { } favor)
            return player == favor.Target
                ? player.HandCards.Select(box => box.Body).Distinct()
                    .Select(card => new Offer(Move.GiveFavor, new("Подношение", $"Отдать «{card.Name}»"), Gift: card))
                    .ToArray()
                : [];
        if (choosingDepth)
            return player == current
                ? [new(Move.Draw, new("Копай глубже", "Взять верхнюю карту")),
                    new(Move.TakeSecond, new("Копай глубже", "Взять вторую карту"))]
                : [];

        if (player != current)
        {
            var shuffle = DataSeed.Shuffle;
            return !player.Alive && !zombieShuffled && session.DrawDeck.Count > 1 &&
                player.HandCards.Any(box => box.Body == shuffle)
                ? [new(Move.Shuffle, new("Зомби", $"{shuffle.Name} · перемешать колоду"), shuffle)]
                : [];
        }

        var moves = new List<Offer> { new(Move.Draw, new("Добор", "Тянуть карту")) }; // тянуть карту
        if (player.Maneuvers.Count >= 2)
            return [.. moves];

        foreach (var card in player.HandCards.Select(box => box.Body).OfType<LootCard>().Distinct())
        {
            if (player.Maneuvers.Contains(card))
                continue;

            var effect = card.Move == Move.Clone ? lastPlayed : card;
            if (effect is null || effect.Move is Move.Clone or Move.Rescue ||
                (card != effect && effect.Move == Move.CatPair))
                continue;

            moves.AddRange(CardChoices(player, card, effect));
        }

        return [.. moves];
    }

    private Offer[] RescueChoices() // выбор после взрыва
    {
        var card = DataSeed.ZombieKitten;
        var rescues = Players.Where(p => !p.Alive)
            .Select(zombie => new Offer(Move.Rescue, new("Спасение", $"{card.Name} · оживить {zombie.Nickname}"), card, zombie))
            .ToList();
        if (rescues.Count == 0)
            rescues.Add(new(Move.Rescue, new("Спасение", $"{card.Name} · остаться с одной жизнью"), card));
        rescues.Add(new(Move.BecomeZombie, new("Спасение", "Стать зомби")));
        return [.. rescues];
    }

    private IEnumerable<Offer> CardChoices(Player player, LootCard card, LootCard effect)
    {
        if (player.Candles < effect.Cost)
            yield break;

        switch (effect.Move)
        {
            case Move.Nope when turnsLeft <= 1:
            case Move.Watch when lastSavedBomb is null || lastRescuer == player || !session.DrawDeck.Contains(lastSavedBomb):
            case Move.Dig or Move.Shuffle when session.DrawDeck.Count < 2:
            case Move.GraveAttack when Players.All(p => p.Alive):
            case Move.GraveRobber when Players.All(p => p.Alive || p.HandCards.Count == 0):
            case Move.CatPair when player.HandCards.Count(box => box.Body == card) < 2:
                yield break;
            case Move.Feed:
                foreach (var zombie in Players.Where(p => !p.Alive))
                    yield return Play(zombie, $"→ {zombie.Nickname}");
                break;
            case Move.Favor or Move.CatPair:
                foreach (var rival in Players.Where(p => p != player && p.Alive && p.HandCards.Count > 0))
                    yield return Play(rival, $"→ {rival.Nickname}");
                break;
            default:
                yield return Play();
                break;
        }

        Offer Play(Player? target = null, string? label = null)
        {
            var name = card == effect ? card.Name : $"{card.Name} → {effect.Name}";
            if (label is not null)
                name += $" {label}";
            if (effect.Cost > 0)
                name += effect.Cost == 1 ? " · 1 свеча" : $" · {effect.Cost} свечи";
            return new(effect.Move, new("Карты", name), card, target, card == effect ? null : effect);
        }
    }

    public string? Apply(Player player, ActionRequest request)
    {
        if (request.Revision != Revision)
            return "Состояние обновилось. Выберите действие ещё раз.";
        var choices = Choices(player);
        if ((uint)request.Index >= (uint)choices.Length) // uint - целое без знака
            return "Это действие сейчас недоступно.";
        var offer = choices[request.Index]; // серверное предложение
        if (offer.Card is { } card)
        {
            TakeFromHand(player, card);
            if (offer.Move == Move.CatPair)
                TakeFromHand(player, card);

            player.Candles -= (offer.Copied ?? card).Cost;
            if (player.Alive)
                player.Maneuvers.Add(card);// запоминаем что сыграли карту

            lastPlayed = card;
            var play = offer.Copied is { } copied
                ? $"{player.Nickname} копирует эффект карты «{copied.Name}»."
                : $"{player.Nickname} разыгрывает «{card.Name}».";
            Log(play, Effect.Play);
        }

        switch (offer.Move) 
        {
            case Move.Abandon:
                Abort();
                break;
            case Move.Draw:
                TakeTurnCard(player);
                break;
            case Move.TakeSecond:
                TakeTurnCard(player, 1);
                break;
            case Move.Rescue:
                Rescue(player, offer.Target);
                break;
            case Move.BecomeZombie:
                BecomeZombie(player);
                FinishTurn(player);
                break;
            case Move.Skip:
                FinishTurn(player);
                break;
            case Move.MegaSkip:
                turnsLeft = 1;
                FinishTurn(player);
                break;
            case Move.Attack:
                FinishTurn(player, 2);
                break;
            case Move.GraveAttack:
                FinishTurn(player, 3 * Players.Count(p => !p.Alive));
                break;
            case Move.Nope:
                turnsLeft = 1;
                break;
            case Move.Dig:
                choosingDepth = true;
                ShowTopCards(1);
                break;
            case Move.Scout:
                ShowTopCards(3);
                break;
            case Move.Watch:
                var position = session.DrawDeck.Count - session.DrawDeck.IndexOf(lastSavedBomb!);
                privateInfo = $"Последний возвращённый «Взрывной котёнок» — карта №{position} сверху.";
                break;
            case Move.Shuffle:
                InitService.Shuffle(session.DrawDeck);
                zombieShuffled |= player != Players[turn];
                MarkScanStale();
                break;
            case Move.Feed:
                foreach (var donor in Players.Where(p => p != player && p.Alive && p.HandCards.Count > 0))
                    offer.Target!.HandCards.Add(TakeRandom(donor));
                break;
            case Move.GraveRobber:
                foreach (var zombie in Players.Where(p => !p.Alive && p.HandCards.Count > 0))
                    ReturnToDeck(TakeRandom(zombie));
                MarkScanStale();
                break;
            case Move.Favor:
                pendingFavor = new(player, offer.Target!);
                break;
            case Move.GiveFavor:
                var requester = pendingFavor!.Requester;
                requester.HandCards.Add(TakeFromHand(player, offer.Gift!));
                pendingFavor = null;
                Log($"{player.Nickname} передаёт карту игроку {requester.Nickname}.", Effect.Play);
                break;
            case Move.CatPair:
                player.HandCards.Add(TakeRandom(offer.Target!));
                break;
        }

        return null;
    }

    private void ShowTopCards(int count)
    {
        var topCards = session.DrawDeck.TakeLast(count).Reverse().Select(box => $"«{box.Body.Name}»");
        privateInfo = $"Карты сверху вниз — {string.Join(", ", topCards)}.";
    }

    private void MarkScanStale()
    {
        if (privateInfo is not null)
            privateInfo = "Порядок карт в колоде изменился.";
    }

    private void TakeTurnCard(Player player, int fromTop = 0) // вытащить карту из общей колоды
    {
        var box = TakeAt(session.DrawDeck, session.DrawDeck.Count - 1 - fromTop);
        lastCard = box.Body.Name; // убираем box
        choosingDepth = false;
        privateInfo = null;
        Log($"{player.Nickname} тянет карту «{box.Body.Name}».", Effect.Draw);

        if (box.Body == DataSeed.ExplodingKitten)
        {
            Log($"{player.Nickname} взорвался.", Effect.Hazard);
            if (player.HandCards.Any(item => item.Body == DataSeed.ZombieKitten))
            {
                pendingExplosion = box;
                return;
            }
            BecomeZombie(player);
        }
        else
        {
            player.HandCards.Add(box);
            player.Candles = Math.Min(4, player.Candles + 1);
        }

        FinishTurn(player);
    }

    private void Rescue(Player player, Player? zombie)
    {
        player.Lives = 1;
        player.Candles = 0;
        lastSavedBomb = pendingExplosion!;
        lastRescuer = player;
        ReturnToDeck(lastSavedBomb);

        Log($"{player.Nickname} остаётся в игре с одной жизнью.", Effect.Recovery);
        if (zombie is not null)
        {
            zombie.Lives = 1;
            Log($"{player.Nickname} возвращает в игру {zombie.Nickname}.", Effect.Recovery);
        }

        FinishTurn(player);
    }

    private void ReturnToDeck(Box card) =>
        session.DrawDeck.Insert(Random.Shared.Next(session.DrawDeck.Count + 1), card);

    private void FinishTurn(Player player, int nextPlayerTurns = 0)
    {
        pendingExplosion = null;
        player.Maneuvers.Clear();
        zombieShuffled = false;
        privateInfo = null;

        var survivors = Players.Where(p => p.Alive).ToArray();
        if (survivors.Length == 1)
            Finish(survivors[0], "последний живой игрок");
        else if (session.DrawDeck.Count == 0)
            Finish(survivors.OrderByDescending(p => p.Lives).ThenByDescending(p => p.Candles).First(),
                "наступил рассвет");
        else if (nextPlayerTurns == 0 && player.Alive && turnsLeft > 1)
            turnsLeft--;
        else
        {
            do { turn = (turn + 1) % Players.Count; } while (!Players[turn].Alive);
            turnsLeft = Math.Max(1, nextPlayerTurns);
        }
    }

    private void BecomeZombie(Player player)
    {
        player.Lives = 0;
        Log($"{player.Nickname} становится зомби.", Effect.Hazard);
    }

    private void Finish(Player player, string reason)
    {
        winner = player;
        Phase = RoomPhase.Finished;
        Log($"Победитель — {player.Nickname}. Причина: {reason}.", Effect.Victory);
    }

    public void Log(string text, Effect effect = Effect.None)
    {
        events.Add(new(++eventId, text, effect));
        if (events.Count > 24)
            events.RemoveAt(0);
    }

    public void AdvanceRevision() => Revision++;

    public void Abort()
    {
        Players.RemoveAll(p => p.Peer is null);
        pendingExplosion = null;
        pendingFavor = null;
        choosingDepth = false;
        Phase = RoomPhase.Lobby;
        winner = null;
        Log("Партия завершена после отключения игрока.");
    }

    public RoomView View(Player player)
    {
        var current = Phase == RoomPhase.Playing ? Players[turn] : null;
        var waitingForRescue = pendingExplosion is not null;
        var prompt = Phase switch
        {
            RoomPhase.Lobby => $"Игроков в комнате: {Players.Count}/{Seats}. Начать партию может первый игрок.",
            RoomPhase.Finished => $"Победитель — {winner!.Nickname}.",
            _ when Paused => "Пауза. Дождитесь переподключения игрока или завершите партию.",
            _ when waitingForRescue && current == player => $"Вы взорвались. Сыграйте «{DataSeed.ZombieKitten.Name}» или станьте зомби.",
            _ when waitingForRescue => $"{current!.Nickname} выбирает, спасаться ли.",
            _ when pendingFavor?.Target == player => $"Выберите карту для игрока {pendingFavor.Requester.Nickname}.",
            _ when pendingFavor is not null => $"{pendingFavor.Target.Nickname} выбирает, какую карту отдать.",
            _ when choosingDepth && current == player => "Выберите, какую карту взять.",
            _ when choosingDepth => $"{current!.Nickname} выбирает, какую карту взять.",
            _ when current == player && turnsLeft > 1 => $"Ваш ход. Осталось ходов подряд: {turnsLeft}.",
            _ when current == player => "Ваш ход. Сыграйте карты или сразу тяните из колоды.",
            _ when !player.Alive => $"Вы зомби. Ходит {current!.Nickname}.",
            _ => $"Ходит {current!.Nickname}."
        };
        var playing = Phase != RoomPhase.Lobby;
        var roster = Players.Select(p => new PlayerView(p.Id, p.Nickname, p.Peer is not null,
            !playing || p.Alive, playing ? p.Lives : 0, playing ? p.HandCards.Count : 0, current == p && waitingForRescue)).ToArray();
        var hand = playing ? player.HandCards.GroupBy(box => box.Body)
            .Select(group => new CardView(group.Key.Name, group.Key.Description, group.Count())).ToArray() : [];

        return new(Revision, Phase, CanStart(player), current?.Id, winner?.Id,
            playing ? session.DrawDeck.Count : 0, playing ? lastCard : null,
            prompt, current == player ? privateInfo : null, playing ? player.Candles : 0,
            roster, hand, Choices(player).Select(c => c.Choice).ToArray(), [.. events]);
    }

    private static Box TakeFromHand(Player player, Card card) =>
        TakeAt(player.HandCards, player.HandCards.FindIndex(box => box.Body == card));

    private static Box TakeRandom(Player player) =>
        TakeAt(player.HandCards, Random.Shared.Next(player.HandCards.Count));

    private static Box TakeAt(List<Box> cards, int index)
    {
        var card = cards[index];
        cards.RemoveAt(index); // удаляет из колоды
        return card;
    }
}
