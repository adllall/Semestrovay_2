namespace Kotiki.Server;

internal sealed class LootCard : Card
{
    public LootCard(string name, string description, Move move, int cost = 0) : base(name, description)
    {
        Move = move;
        Cost = cost;
    }

    public Move Move { get; }
    public int Cost { get; }
    public override CardType Type() => CardType.Loot;
}
