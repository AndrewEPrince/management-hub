-- SBV on the stat line itself: per player, per season, per TIER.
--
-- Until now a season's SBV was only kept in sbv_snapshots, one row per player per season. A
-- player who played in two tiers that season has a different SBV in each, and that table can
-- hold only one of them, so the other tier's line showed the wrong figure. The "Aggregate
-- RPV" tab — already read for IDR and RPV — gives SBV per tier, so it is stored here beside
-- them. Where a season has no such tab, screens fall back to the single figure as before.
ALTER TABLE player_stats ADD COLUMN sbv REAL;

-- Seasons whose IDR and RPV were read before this column existed are read once more, so the
-- SBV beside them is filled in. A sync skips a season that already has ratings; clearing them
-- is what marks these as still to do.
UPDATE player_stats SET idr = NULL, rpv = NULL;
