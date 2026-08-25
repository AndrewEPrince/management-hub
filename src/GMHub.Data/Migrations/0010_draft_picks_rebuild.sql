-- Draft picks now come from the Draft Board's own Picks/Futures tabs rather than the
-- Franchise Hub's DraftBoardImport mirror. The new source carries the owning franchise
-- directly and marks which picks are already committed to a keeper.
DROP TABLE IF EXISTS draft_picks;

CREATE TABLE draft_picks (
    pick_id INTEGER PRIMARY KEY AUTOINCREMENT,
    season TEXT NOT NULL,
    tier_id INTEGER NOT NULL REFERENCES tiers(tier_id),
    round INTEGER NOT NULL,
    -- Current picks have a real slot; futures don't exist on a board yet, so both are NULL.
    overall_number INTEGER,
    within_round_position INTEGER,
    origin_franchise_id INTEGER REFERENCES franchises(franchise_id),
    owning_franchise_id INTEGER REFERENCES franchises(franchise_id),
    is_future INTEGER NOT NULL DEFAULT 0,
    -- Free text from the sheet's "Keeper?" column: a pick already spoken for by a keeper
    -- is not available to spend elsewhere.
    keeper_note TEXT,
    synced_at TEXT NOT NULL
);

CREATE INDEX idx_picks_owner ON draft_picks(owning_franchise_id, tier_id, round);
CREATE INDEX idx_picks_season ON draft_picks(season, is_future);
