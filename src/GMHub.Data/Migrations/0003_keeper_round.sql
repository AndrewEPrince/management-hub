-- RosterHub's "Keeper" column holds the keeper ROUND NUMBER (1 = 1st-round keeper,
-- 2 = 2nd-round keeper, ...), not a yes/no flag. That round is load-bearing for the
-- league's keeper rule — keeping a player requires owning a pick in that same round —
-- so it must be preserved, not flattened to a boolean.
-- roster_entries is a pure synced mirror (fully replaced each sync), so recreating it
-- is safe: the next sync repopulates it.

DROP TABLE roster_entries;

CREATE TABLE roster_entries (
    roster_entry_id INTEGER PRIMARY KEY AUTOINCREMENT,
    team_id INTEGER NOT NULL REFERENCES teams(team_id),
    player_id INTEGER NOT NULL REFERENCES players(player_id),
    season TEXT NOT NULL,
    mmr REAL,
    keeper_round INTEGER, -- NULL = not a keeper; 1..N = keeper requiring a pick in that round
    prior_tier_id INTEGER REFERENCES tiers(tier_id),
    sbv REAL,
    is_watchlist INTEGER NOT NULL DEFAULT 0,
    synced_at TEXT NOT NULL
);
