-- Reorients the app onto its own data model, sourced from each dataset's OWN sheet
-- rather than the Franchise Hub's derived dashboard tabs:
--   player_pool     <- Contracts sheet, "Contracts" tab (rostered) + "Master Contracts" (FAs)
--   tier_defs       <- Contracts sheet, "Tiers" tab (team counts + MMR bands)
--   sbv_snapshots   <- RPV sheet, "Aggregate RPV" tab, joined on rsc_id, tagged with its season
--   shortlist_*     <- app-local planning data; never synced anywhere
-- roster_entries/draft_picks stay defined but are no longer fed from the Franchise Hub.

CREATE TABLE player_pool (
    rsc_id TEXT PRIMARY KEY,
    player_name TEXT NOT NULL,
    franchise_name TEXT,          -- NULL = free agent
    team_name TEXT,
    tier_id INTEGER REFERENCES tiers(tier_id),
    base_mmr REAL,
    current_mmr REAL,
    contract_status TEXT,
    contract_length INTEGER,
    is_captain INTEGER NOT NULL DEFAULT 0,
    synced_at TEXT NOT NULL
);

CREATE INDEX idx_player_pool_name ON player_pool(player_name);
CREATE INDEX idx_player_pool_franchise ON player_pool(franchise_name, tier_id);

CREATE TABLE tier_defs (
    tier_id INTEGER PRIMARY KEY REFERENCES tiers(tier_id),
    team_count INTEGER,           -- drives pick valuation's within-round position math
    max_mmr REAL,
    min_mmr REAL,
    cap REAL,                     -- from the Teams tab's "Tier Cap"
    synced_at TEXT NOT NULL
);

-- SBV and the tier a player last played in are historical: they come from a specific
-- season's RPV sheet, so the season is recorded and surfaced in the UI rather than
-- being presented as if it were current.
CREATE TABLE sbv_snapshots (
    rsc_id TEXT NOT NULL,
    season TEXT NOT NULL,
    player_name TEXT,
    prior_tier_id INTEGER REFERENCES tiers(tier_id),
    sbv REAL,
    games_played INTEGER,
    rpv REAL,
    synced_at TEXT NOT NULL,
    PRIMARY KEY (rsc_id, season)
);

-- A shortlist is one team's (franchise + tier) ranked plan. Ranks are 1..n and the
-- top 4 are the planned roster, so ordering is the feature, not a display detail.
CREATE TABLE shortlist_entries (
    entry_id INTEGER PRIMARY KEY AUTOINCREMENT,
    franchise_name TEXT NOT NULL,
    tier_id INTEGER NOT NULL REFERENCES tiers(tier_id),
    rank INTEGER NOT NULL,
    rsc_id TEXT,                  -- NULL allowed: a hand-typed target not in the pool yet
    player_name TEXT NOT NULL,
    notes TEXT,
    created_at TEXT NOT NULL
);

CREATE UNIQUE INDEX idx_shortlist_rank ON shortlist_entries(franchise_name, tier_id, rank);
