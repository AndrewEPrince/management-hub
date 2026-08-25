-- Tryout Hub, rebuilt against how the league actually runs a tryout.
--
-- The two tables 0001 created assumed a flat list of games with team names in JSON and a
-- stored per-player win total. The real shape is different in three ways:
--   * A numbered row is a ROTATION played as a SERIES, so it carries a Blue and an Orange win
--     count rather than a single winner.
--   * The rotations are not typed in — they are every distinct way to split the participants,
--     so they are generated and the GM only fills in scores.
--   * The win total is DERIVED from those series. Storing it, as the sheet does, is how it
--     drifts out of step with the results underneath it.
--
-- This is app-local, like the trade board: no league sheet carries a tryout, and a sync must
-- never overwrite a GM's own scouting notes.

DROP TABLE IF EXISTS tryout_games;
DROP TABLE IF EXISTS tryout_player_notes;

CREATE TABLE tryout_sessions (
    session_id      INTEGER PRIMARY KEY AUTOINCREMENT,
    franchise_name  TEXT NOT NULL,
    name            TEXT NOT NULL,
    tier_id         INTEGER,
    tier            TEXT,
    created_at      TEXT NOT NULL,
    updated_at      TEXT NOT NULL
);

CREATE INDEX idx_tryout_sessions_franchise ON tryout_sessions(franchise_name, created_at DESC);

-- `seat` rather than a name is the key, so renaming a participant mid-session (they turn up
-- under a different handle, or you fix a typo) never orphans the rotations they appear in.
-- Seat 0 is the anchor: the generator fixes it on Blue to enumerate the splits without
-- producing each one twice with the colours swapped.
CREATE TABLE tryout_participants (
    session_id      INTEGER NOT NULL REFERENCES tryout_sessions(session_id) ON DELETE CASCADE,
    seat            INTEGER NOT NULL,
    player_name     TEXT NOT NULL,
    rsc_id          TEXT,      -- matched into player_pool when a confident match exists
    note            TEXT,
    verdict         TEXT,      -- priority | offer | depth | pass; null means undecided
    PRIMARY KEY (session_id, seat)
);

-- blue/orange hold JSON arrays of seat numbers. A null win count means the rotation has not
-- been played yet, which is different from a 0–0 draw and has to stay distinguishable: eight
-- of the ten rotations in the reference session were never played.
--
-- `lobby` is part of the key because twelve or more players run two lobbies side by side, and
-- both play the round with the same number at the same time. Bench is per ROUND rather than
-- per lobby — someone sitting out is sitting out of the whole round — so it lives on its own
-- table rather than being repeated on each lobby's row.
CREATE TABLE tryout_rotations (
    session_id      INTEGER NOT NULL REFERENCES tryout_sessions(session_id) ON DELETE CASCADE,
    rotation_number INTEGER NOT NULL,
    lobby           INTEGER NOT NULL DEFAULT 1,
    blue_seats      TEXT NOT NULL,
    orange_seats    TEXT NOT NULL,
    blue_wins       INTEGER,
    orange_wins     INTEGER,
    PRIMARY KEY (session_id, rotation_number, lobby)
);

CREATE TABLE tryout_bench (
    session_id      INTEGER NOT NULL REFERENCES tryout_sessions(session_id) ON DELETE CASCADE,
    rotation_number INTEGER NOT NULL,
    bench_seats     TEXT NOT NULL DEFAULT '[]',
    PRIMARY KEY (session_id, rotation_number)
);
