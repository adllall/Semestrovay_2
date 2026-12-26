namespace Kotiki.Server;

internal enum CardType
{
    Loot,
    Door
}

internal abstract class Card
{
    protected Card(string name, string description)
    {
        Name = name;
        Description = description;
    }

    public string Name { get; }
    public string Description { get; }

    public abstract CardType Type();
}
