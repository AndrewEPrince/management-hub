-- SBV and prior tier fall back to the most recent EARLIER season a player appears in, so
-- several seasons coexist and each player's figures carry their own season label.
--
-- season_num is the numeric part of the season ("S26" -> 26): needed because sorting the
-- text would put "S9" after "S26", picking the wrong season as most recent.
ALTER TABLE sbv_snapshots ADD COLUMN season_num INTEGER;

UPDATE sbv_snapshots
SET season_num = CAST(REPLACE(REPLACE(season, 'S', ''), 's', '') AS INTEGER)
WHERE season LIKE 'S%' AND season_num IS NULL;

CREATE INDEX idx_sbv_lookup ON sbv_snapshots(rsc_id, season_num DESC);

-- A free-text plan per team: what the GM is actually trying to do with this tier.
-- App-local like the shortlist; never synced anywhere.
CREATE TABLE team_plan_notes (
    franchise_name TEXT NOT NULL,
    tier_id INTEGER NOT NULL REFERENCES tiers(tier_id),
    notes TEXT,
    updated_at TEXT NOT NULL,
    PRIMARY KEY (franchise_name, tier_id)
);
