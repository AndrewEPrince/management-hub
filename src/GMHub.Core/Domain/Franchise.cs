namespace GMHub.Core.Domain;

public sealed record Franchise(int Id, string FranchiseName, string? GmDisplayName, string? Prefix = null, string? DiscordId = null);
