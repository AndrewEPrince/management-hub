namespace GMHub.Core.Domain;

/// <summary>
/// Mirrors one row of DraftBoardImport (Tier | Round # | Pick # | Pck/Rd | Pick Origin | Pick Owner).
/// Origin/Owner are franchise display names as the sheet stores them; the data layer
/// resolves/upserts them against the franchises table rather than requiring IDs here.
/// </summary>
public sealed record DraftPick(
    Tier Tier,
    int Round,
    int OverallNumber,
    int WithinRoundPosition,
    string OriginFranchiseName,
    string OwningFranchiseName,
    bool IsFuture = false,
    string? Season = null);
