-- ===== Synced tables (read-only mirrors of Google Sheets — never written by app UI) =====

CREATE TABLE tiers (
    tier_id INTEGER PRIMARY KEY, -- matches GMHub.Core.Domain.Tier's int values (Legend=0 .. Amateur=9)
    name TEXT NOT NULL UNIQUE,
    rank_order INTEGER NOT NULL
);

-- "Franchise" (e.g. "Art Club") and "GM" (e.g. "Irishhhh") are two distinct identities
-- in the league sheets — franchise_name is the stable key; gm_display_name is whoever
-- currently runs it (DraftBoardImport's Pick Origin/Owner columns are GM names, not
-- franchise names, and must be resolved against this table, not stored directly).
CREATE TABLE franchises (
    franchise_id INTEGER PRIMARY KEY AUTOINCREMENT,
    franchise_name TEXT NOT NULL UNIQUE,
    gm_display_name TEXT,
    prefix TEXT,
    discord_id TEXT
);

CREATE TABLE teams (
    team_id INTEGER PRIMARY KEY AUTOINCREMENT,
    franchise_id INTEGER REFERENCES franchises(franchise_id),
    tier_id INTEGER NOT NULL REFERENCES tiers(tier_id),
    name TEXT,
    UNIQUE (franchise_id, tier_id)
);

CREATE TABLE players (
    player_id INTEGER PRIMARY KEY AUTOINCREMENT,
    display_name TEXT NOT NULL UNIQUE,
    discord_id TEXT,
    current_team_id INTEGER REFERENCES teams(team_id)
);

CREATE TABLE roster_entries (
    roster_entry_id INTEGER PRIMARY KEY AUTOINCREMENT,
    team_id INTEGER NOT NULL REFERENCES teams(team_id),
    player_id INTEGER NOT NULL REFERENCES players(player_id),
    season TEXT NOT NULL,
    mmr REAL,
    keeper INTEGER NOT NULL DEFAULT 0,
    prior_tier_id INTEGER REFERENCES tiers(tier_id),
    sbv REAL,
    is_watchlist INTEGER NOT NULL DEFAULT 0,
    synced_at TEXT NOT NULL
);

CREATE TABLE team_caps (
    team_id INTEGER NOT NULL REFERENCES teams(team_id),
    season TEXT NOT NULL,
    cap REAL,
    remaining_mmr REAL,
    synced_at TEXT NOT NULL,
    PRIMARY KEY (team_id, season)
);

CREATE TABLE draft_picks (
    pick_id INTEGER PRIMARY KEY AUTOINCREMENT,
    season TEXT,
    tier_id INTEGER NOT NULL REFERENCES tiers(tier_id),
    round INTEGER NOT NULL,
    overall_number INTEGER,
    within_round_position INTEGER,
    origin_franchise_id INTEGER REFERENCES franchises(franchise_id),
    owning_franchise_id INTEGER REFERENCES franchises(franchise_id),
    is_future INTEGER NOT NULL DEFAULT 0,
    used_on_player_id INTEGER REFERENCES players(player_id)
);

-- Mirrors TradeBoardHub exactly: Tier | Trade Up | Trade Down | Trade For | Trade Away | Players | Notes | GM Notes
CREATE TABLE trade_board_entries (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    tier_id INTEGER NOT NULL REFERENCES tiers(tier_id),
    category TEXT NOT NULL CHECK (category IN ('trade_up','trade_down','trade_for','trade_away','players')),
    text TEXT,
    notes TEXT,
    gm_notes TEXT,
    synced_at TEXT NOT NULL
);

-- Mirrors TryoutHub: a scrimmage log, not a registration form.
CREATE TABLE tryout_games (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    game_number INTEGER NOT NULL,
    blue_team_json TEXT NOT NULL,
    orange_team_json TEXT NOT NULL,
    blue_wins INTEGER,
    orange_wins INTEGER,
    synced_at TEXT NOT NULL
);

CREATE TABLE tryout_player_notes (
    player_name TEXT PRIMARY KEY,
    total_wins INTEGER,
    notes TEXT,
    synced_at TEXT NOT NULL
);

CREATE TABLE player_stats (
    player_id INTEGER NOT NULL REFERENCES players(player_id),
    season TEXT NOT NULL,
    score REAL, goals REAL, assists REAL, saves REAL, shots REAL,
    shooting_pct REAL, demos_taken REAL, demos_inflicted REAL,
    extra_json TEXT, -- overflow for unverified PlayerStats columns until schema is confirmed
    synced_at TEXT NOT NULL,
    PRIMARY KEY (player_id, season)
);

CREATE TABLE standings (
    season TEXT NOT NULL, tier_id INTEGER NOT NULL REFERENCES tiers(tier_id), franchise_id INTEGER NOT NULL REFERENCES franchises(franchise_id),
    wins INTEGER, losses INTEGER, points REAL, rank INTEGER,
    synced_at TEXT NOT NULL,
    PRIMARY KEY (season, tier_id, franchise_id)
);

CREATE TABLE schedule_matches (
    match_id INTEGER PRIMARY KEY AUTOINCREMENT,
    season TEXT NOT NULL, tier_id INTEGER NOT NULL REFERENCES tiers(tier_id), week INTEGER,
    home_team_id INTEGER REFERENCES teams(team_id), away_team_id INTEGER REFERENCES teams(team_id),
    home_score REAL, away_score REAL, played INTEGER NOT NULL DEFAULT 0,
    synced_at TEXT NOT NULL
);

CREATE TABLE sync_runs (
    sync_run_id INTEGER PRIMARY KEY AUTOINCREMENT,
    started_at TEXT NOT NULL,
    finished_at TEXT,
    status TEXT NOT NULL CHECK (status IN ('running','succeeded','partial','failed')),
    error_message TEXT,
    tabs_synced TEXT -- JSON array of tab names that succeeded this run
);

-- ===== Planning ("what-if") tables — never synced back to Sheets =====

CREATE TABLE plan_scenarios (
    plan_id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    created_at TEXT NOT NULL,
    based_on_sync_run_id INTEGER REFERENCES sync_runs(sync_run_id)
);

CREATE TABLE plan_roster_moves (
    plan_move_id INTEGER PRIMARY KEY AUTOINCREMENT,
    plan_id INTEGER NOT NULL REFERENCES plan_scenarios(plan_id),
    action TEXT NOT NULL CHECK (action IN ('keep','cut','draft_hypothetical','trade_hypothetical')),
    player_id INTEGER REFERENCES players(player_id),
    team_id INTEGER REFERENCES teams(team_id),
    pick_id INTEGER REFERENCES draft_picks(pick_id),
    notes TEXT
);

INSERT INTO tiers (tier_id, name, rank_order) VALUES
    (0, 'Legend', 0), (1, 'Premier', 1), (2, 'Master', 2), (3, 'Elite', 3), (4, 'Veteran', 4),
    (5, 'Rival', 5), (6, 'Challenger', 6), (7, 'Prospect', 7), (8, 'Contender', 8), (9, 'Amateur', 9);
