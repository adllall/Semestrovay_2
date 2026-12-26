namespace Kotiki.Server;

internal sealed class DoorCard : Card
{
    public DoorCard(string name, string description) : base(name, description)
    {
    }

    public override CardType Type() => CardType.Door;
}
