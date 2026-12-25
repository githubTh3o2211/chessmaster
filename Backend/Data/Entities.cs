namespace ChessMaster.Data;

public sealed class User
{
    public Guid Id { get; set; }
    public required string Username { get; set; }
    /// <summary>Kleingeschrieben; traegt die Eindeutigkeit ohne Gross-/Kleinschreibung.</summary>
    public required string NormalizedName { get; set; }
    public required string PasswordHash { get; set; }
    public string Avatar { get; set; } = "w_knight";
    public bool IsAdmin { get; set; }
    public bool IsBanned { get; set; }
    /// <summary>Steht in jedem Token des Kontos; Hochzaehlen macht alle bisher ausgestellten ungueltig.</summary>
    public int TokenVersion { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public List<Rating> Ratings { get; set; } = [];

    /// <summary>Kennung in Tokens und im Spielprotokoll. Gaeste haben stattdessen "g" + Zufallswert.</summary>
    public string PlayerId => Id.ToString("N");
}

public sealed class Rating
{
    public const int Initial = 1200;
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public required string Category { get; set; }
    public int Value { get; set; } = Initial;
    public int Games { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }
}

public sealed class Game
{
    public required string Id { get; set; }
    public required string WhiteId { get; set; }
    public required string BlackId { get; set; }
    public required string WhiteName { get; set; }
    public required string BlackName { get; set; }
    public int BaseSeconds { get; set; }
    public int IncrementSeconds { get; set; }
    public required string Category { get; set; }
    public bool Rated { get; set; }
    public required string Result { get; set; }
    public required string Reason { get; set; }
    /// <summary>UCI-Zuege, durch Leerzeichen getrennt.</summary>
    public required string Moves { get; set; }
    public int Plies { get; set; }
    public int? WhiteDelta { get; set; }
    public int? BlackDelta { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime EndedAt { get; set; }
}

/// <summary>Zwischenstand einer laufenden Partie, damit sie einen Neustart des Multiplayer-Dienstes uebersteht.</summary>
public sealed class LiveGame
{
    public required string Id { get; set; }
    public required string State { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class Friendship
{
    public Guid RequesterId { get; set; }
    public User? Requester { get; set; }
    public Guid AddresseeId { get; set; }
    public User? Addressee { get; set; }
    public bool Accepted { get; set; }
    public DateTime CreatedAt { get; set; }
}
