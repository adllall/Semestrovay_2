namespace Kotiki.Server;

internal sealed class Box
{
    public Box(Card body)
    {
        Body = body;
    }

    public Card Body { get; }
}
