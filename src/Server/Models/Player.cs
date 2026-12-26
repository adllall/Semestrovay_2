namespace Kotiki.Server;

internal sealed class Player
{
    public Player(string nickname, string email, string token)
    {
        Nickname = nickname;
        Email = email;
        Token = token;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public string Nickname { get; }
    public string Email { get; }
    public string Token { get; }
    public Peer? Peer { get; set; } // ссылка на текущее подключение
    public int Lives { get; set; } = 3;
    public bool Alive => Lives > 0;
    public int Candles { get; set; } = 2; // свечи
    public List<Box> HandCards { get; } = new List<Box>();
    public HashSet<LootCard> Maneuvers { get; } = new HashSet<LootCard>();
}
