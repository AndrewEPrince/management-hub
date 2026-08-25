-- The season's FIXTURE list: who plays whom on which match day, and when.
--
-- Deliberately separate from schedule_matches. That table is built from the game log and records
-- what was PLAYED — games, wins, goals. This one comes from the league's schedule sheet and
-- records what is SCHEDULED, including match days nobody has played yet. Folding them together
-- would mean a fixture could not exist until it had a result, which is the wrong way round for
-- the question a GM actually asks: who am I playing next, and when.

CREATE TABLE IF NOT EXISTS season_fixtures (
    id            INTEGER PRIMARY KEY,
    season        TEXT    NOT NULL,
    tier          TEXT    NOT NULL,   -- the tab name: Legend, Premier, Master, …
    tier_num      INTEGER,            -- rank for ordering; NULL when the tier is unrecognised
    conference    TEXT,               -- "Solar Conference" / "Lunar Conference"; NULL in single-block tiers
    match_day     TEXT    NOT NULL,   -- "Match Day 1", "Preseason 2"
    match_day_num INTEGER,            -- sortable position within the season
    is_preseason  INTEGER NOT NULL DEFAULT 0,
    played_on     TEXT,               -- ISO date, NULL if the sheet left it blank
    team          TEXT    NOT NULL,
    opponent      TEXT    NOT NULL,
    synced_at     TEXT    NOT NULL
);

-- The two questions the season view asks: every fixture for one team, and a whole tier's
-- match day at once.
CREATE INDEX IF NOT EXISTS ix_season_fixtures_team ON season_fixtures (season, team);
CREATE INDEX IF NOT EXISTS ix_season_fixtures_tier ON season_fixtures (season, tier, match_day_num);
