namespace Kotiki.Server;

internal sealed class SessionContext
{
    public List<Player> Players { get; } = new List<Player>();
    public List<Box> DrawDeck { get; } = new List<Box>(); // общая колода
}
