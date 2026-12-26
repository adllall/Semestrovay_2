namespace Kotiki.Server;

internal sealed class InitService
{
    public void Generate(SessionContext session)
    {
        session.DrawDeck.Clear(); // очищает колоду перед новой партией
        var startingCards = new List<Box>();
        foreach (var box in DataSeed.CreateCards())
        {
            if (box.Body.Type() == CardType.Door)
                session.DrawDeck.Add(box);
            else
                startingCards.Add(box);
        }

        Shuffle(startingCards); // пермешиваем обычные карты
        foreach (var player in session.Players)
        {
            player.HandCards.Clear();
            for (var i = 0; i < 7; i++)
            {
                var lastIndex = startingCards.Count - 1;
                player.HandCards.Add(startingCards[lastIndex]);
                startingCards.RemoveAt(lastIndex);
            }
            player.HandCards.Add(new Box(DataSeed.ZombieKitten));
        }
        session.DrawDeck.AddRange(startingCards);
        session.DrawDeck.Add(new Box(DataSeed.ZombieKitten)); // каждому добавляем зомби котенка
        Shuffle(session.DrawDeck);
    }

    public static void Shuffle(List<Box> deck)
    {
        for (var i = deck.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (deck[i], deck[j]) = (deck[j], deck[i]);
        }
    }
}
