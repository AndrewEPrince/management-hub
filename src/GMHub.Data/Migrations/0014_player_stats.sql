-- Per-season player stats from each season's RPV sheet "Stats" tab.
--
-- Rebuilt rather than altered: the original was a speculative shell keyed by the old
-- players.player_id, carried no games played, win/loss, per-game rates or accolades, and
-- never held a row.
--
-- Keyed by (rsc_id, season, tier_id) because a player can appear TWICE in one season — the
-- real sheet has Timbo in both Premier and Master for S26, with separate game counts. Keying
-- on player and season alone would silently drop one of the two rows.
DROP TABLE IF EXISTS player_stats;

CREATE TABLE player_stats (
    rsc_id TEXT NOT NULL,
    season TEXT NOT NULL,
    season_num INTEGER,
    tier_id INTEGER NOT NULL REFERENCES tiers(tier_id),
    player_name TEXT,
    team TEXT,

    games_played INTEGER,
    wins INTEGER,
    losses INTEGER,
    win_pct REAL,
    mvps INTEGER,

    -- Season totals, as the sheet reports them.
    score REAL, goals REAL, assists REAL, saves REAL, shots REAL,
    shooting_pct REAL,

    -- Per-game rates, also straight from the sheet rather than recomputed, so the app agrees
    -- with what a GM sees when they open the spreadsheet.
    score_pg REAL, goals_pg REAL, assists_pg REAL, saves_pg REAL, shots_pg REAL,

    cycles INTEGER, hat_tricks INTEGER, playmakers INTEGER, saviors INTEGER,
    -- The sheet gives demo totals only; per-game is derived when needed.
    demos_inflicted INTEGER, demos_taken INTEGER,

    synced_at TEXT NOT NULL,
    PRIMARY KEY (rsc_id, season, tier_id)
);

-- Career lookups walk a player's seasons newest-first.
CREATE INDEX idx_stats_player ON player_stats(rsc_id, season_num DESC);
-- Percentiles compare everyone within one season and tier.
CREATE INDEX idx_stats_peers ON player_stats(season, tier_id);
