-- IDR and RPV, per player per season per tier.
--
-- Both come from the "Aggregate RPV" tab of each season's RPV sheet — the same sheet the
-- demos and accolades are already read from. They sit on the stat line rather than beside
-- SBV in sbv_snapshots because that table keeps one row per player per season, and a player
-- who played in two tiers has a different IDR and RPV in each.
--
-- NULL means not read yet, or the sheet has no figure for that player.
ALTER TABLE player_stats ADD COLUMN idr REAL;
ALTER TABLE player_stats ADD COLUMN rpv REAL;
