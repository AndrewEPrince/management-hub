namespace GMHub.Core.Domain;

public sealed record Player(int Id, string DisplayName, string? DiscordId = null, int? CurrentTeamId = null);

public sealed record RosterEntry(
    Tier Tier,
    string PlayerName,
    string Season,
    double? Mmr,
    int? KeeperRound,
    Tier? PriorTier,
    double? Sbv,
    bool IsWatchlist)
{
    /// <summary>Keeping this player requires owning a pick in <see cref="KeeperRound"/>.</summary>
    public bool IsKeeper => KeeperRound is > 0;
}
