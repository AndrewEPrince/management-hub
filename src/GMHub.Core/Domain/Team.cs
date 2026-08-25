namespace GMHub.Core.Domain;

public sealed record Team(int Id, int FranchiseId, Tier Tier, string? Name = null);

public sealed record TeamCap(int TeamId, string Season, double Cap, double RemainingMmr);
