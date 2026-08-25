-- Standings and schedule, rebuilt against the real source.
--
-- The two tables 0001 created were designed before the source was known and neither fits
-- what the league actually records:
--   * `standings` was keyed by franchise with only wins/losses/points/rank. The real table
--     is per TEAM and carries conference, division, games played, win %, PWE, SBV and the
--     full goal/shot lines — none of which had a column.
--   * `schedule_matches` assumed home/away with a week number and a single score per side.
--     The league has no home/away and no weeks: it records Match # and Game #, and a match
--     is a series of games, so one score per side cannot represent a result.
--
-- Source is the season's SBV sheet — `Team Stats` and `game_Data` — which the sync already
-- opens for player stats. Nothing here comes from the Franchise Hub.

DROP TABLE IF EXISTS standings;
DROP TABLE IF EXISTS schedule_matches;

-- One row per team per season. Team names are not unique across tiers (a franchise fields a
-- differently-named team in each), so tier is part of the key.
CREATE TABLE standings (
    season          TEXT    NOT NULL,
    season_num      INTEGER NOT NULL,
    tier_id         INTEGER REFERENCES tiers(tier_id),
    tier            TEXT,
    team            TEXT    NOT NULL,
    franchise       TEXT,
    conference      TEXT,
    division        TEXT,
    games_played    INTEGER,
    wins            INTEGER,
    losses          INTEGER,
    win_pct         REAL,
    pwe             REAL,   -- the sheet's own expected-win column
    sbv             REAL,
    team_score      REAL,   -- TS
    points          REAL,   -- P
    goals           INTEGER,
    assists         INTEGER,
    saves           INTEGER,
    shots           INTEGER,
    shooting_pct    REAL,
    goals_against   INTEGER,
    shots_against   INTEGER,
    synced_at       TEXT    NOT NULL,
    PRIMARY KEY (season, tier, team)
);

CREATE INDEX idx_standings_season ON standings(season_num DESC, tier, win_pct DESC);
CREATE INDEX idx_standings_franchise ON standings(franchise);

-- One row per team per match — so each match is stored TWICE, once from each side's point of
-- view. That is deliberate: every question this feeds ("show me my team's season") is asked
-- from one team's side, and the alternative (one row per match with an arbitrary side picked
-- as "home") would make every such query a two-way OR-join against a distinction the league
-- does not actually make.
--
-- A match is a series, so the result is wins/losses across its games rather than one score.
CREATE TABLE schedule_matches (
    season          TEXT    NOT NULL,
    season_num      INTEGER NOT NULL,
    tier_id         INTEGER REFERENCES tiers(tier_id),
    tier            TEXT    NOT NULL,
    match_number    INTEGER NOT NULL,
    team            TEXT    NOT NULL,
    opponent        TEXT    NOT NULL,
    games           INTEGER NOT NULL,
    wins            INTEGER NOT NULL,
    losses          INTEGER NOT NULL,
    goals_for       INTEGER,
    goals_against   INTEGER,
    synced_at       TEXT    NOT NULL,
    PRIMARY KEY (season, tier, match_number, team)
);

CREATE INDEX idx_schedule_team ON schedule_matches(season_num DESC, tier, team, match_number);
