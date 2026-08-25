-- Discord IDs come from the Contracts sheet's MMS tab (RSC ID | Player Name | Discord ID),
-- which is the league's player registry. They're what the trade message pings, so a trade
-- involving a player is only fully usable once these are loaded.
ALTER TABLE player_pool ADD COLUMN discord_id TEXT;
