namespace Kotiki.Server;

internal static class DataSeed
{
    public static readonly DoorCard ExplodingKitten = new("Взрывной котёнок", "Сыграй «Зомби-котёнка» или стань зомби.");
    public static readonly LootCard ZombieKitten = new("Зомби-котёнок", "При взрыве сохрани 1 жизнь, погаси свечи и верни опасную карту в колоду. Если есть зомби, оживи одного.", Move.Rescue);
    public static readonly LootCard Attack = new("Нападай (2x)", "Заверши свои ходы без добора. Следующий живой игрок получает два хода.", Move.Attack);
    public static readonly LootCard Nope = new("Неть", "Отмени свои дополнительные ходы от атаки. Стоит 1 свечу.", Move.Nope, 1);
    public static readonly LootCard Watch = new("Зри в котень", "Тайно узнай, где в колоде опасная карта, которую вернул другой игрок после спасения.", Move.Watch);
    public static readonly LootCard Skip = new("Слиняй", "Заверши текущий ход без добора.", Move.Skip);
    public static readonly LootCard MegaSkip = new("Мега-слиняй", "Заверши все свои оставшиеся ходы без добора.", Move.MegaSkip);
    public static readonly LootCard Scout = new("Подсмуртри грядущее (3x)", "Тайно посмотри до трёх верхних карт. Стоит 1 свечу.", Move.Scout, 1);
    public static readonly LootCard Shuffle = new("Затасуй", "Перемешай колоду. Зомби могут сыграть в чужой ход.", Move.Shuffle);
    public static readonly LootCard Feed = new("Подкорми муртвяков", "Выбери зомби. Остальные живые игроки дают ему по случайной карте из руки.", Move.Feed);
    public static readonly LootCard Clone = new("Котирование", "Повтори последнюю сыгранную карту и оплати её стоимость. Спасение, пара и другое «Котирование» не копируются.", Move.Clone);
    public static readonly LootCard GraveRobber = new("Раскотитель могил", "Замешай в колоду по одной случайной карте из руки каждого зомби.", Move.GraveRobber);
    public static readonly LootCard Favor = new("Подлижись", "Выбери живого соперника. Он отдаст тебе одну карту по своему выбору.", Move.Favor);
    public static readonly LootCard Dig = new("Копай глубже", "Посмотри верхнюю карту. Заверши ход, взяв её или вторую карту.", Move.Dig);
    public static readonly LootCard GraveAttack = new("Нападай из мяугилы", "Заверши свои ходы без добора. Следующий живой получает по три хода за каждого зомби. Стоит 2 свечи.", Move.GraveAttack, 2);
    public static readonly LootCard CatCards = new("Кошкокарты", "Сыграй две такие карты вместе, чтобы взять случайную карту у живого соперника.", Move.CatPair);

    public static List<Box> CreateCards()
    {
        var cards = new List<Box>();
        AddCopies(ExplodingKitten, 7);
        AddCopies(Attack, 4);
        AddCopies(Nope, 4);
        AddCopies(Watch, 3);
        AddCopies(Skip, 4);
        AddCopies(MegaSkip, 3);
        AddCopies(Scout, 4);
        AddCopies(Shuffle, 4);
        AddCopies(Feed, 3);
        AddCopies(Clone, 3);
        AddCopies(GraveRobber, 2);
        AddCopies(Favor, 4);
        AddCopies(Dig, 4);
        AddCopies(GraveAttack, 2);
        AddCopies(CatCards, 8);
        return cards;

        void AddCopies(Card card, int count)
        {
            for (var i = 0; i < count; i++)
                cards.Add(new Box(card));
        }
    }

}
