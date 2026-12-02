-- The longlist: everyone the franchise is looking at, before any of them is ranked for a team.
--
-- It sits one step ahead of the shortlist. A shortlist is one team's ranked plan; the longlist
-- is franchise-wide and unranked, and holds the two things that belong to a PLAYER rather than
-- to a team or a tryout night: what the scouts thought of them, and what you decided to do.
--
-- App-local, like the shortlist and the tryouts. No league sheet carries any of this, and a
-- sync must never touch it.

CREATE TABLE longlist_entries (
    entry_id        INTEGER PRIMARY KEY AUTOINCREMENT,
    franchise_name  TEXT NOT NULL,
    rsc_id          TEXT,          -- NULL allowed: a hand-typed name not in the pool yet
    player_name     TEXT NOT NULL,
    designation     TEXT,          -- priority | draft | sign | dnd; NULL means undecided
    target_round    INTEGER,       -- 1..6, the earliest round you would spend; NULL undecided
    created_at      TEXT NOT NULL
);

-- One card per player. Keyed like the shortlist's own uniqueness rule, so a pool player is
-- matched by RSC ID (which survives a rename) and a typed name by the name itself.
CREATE UNIQUE INDEX idx_longlist_unique_player
    ON longlist_entries(franchise_name, COALESCE(rsc_id, player_name));

-- Who a scout key belongs to. Ratings are keyed by something stable (a Discord user id once
-- someone has logged in), and that is not a thing to show on a card, so the name to display
-- is kept here. A key with no row is shown as it is.
CREATE TABLE scouts (
    scout         TEXT PRIMARY KEY,
    display_name  TEXT NOT NULL
);

-- One row per scout per player, holding exactly what that scout typed.
--
-- The RAW number is what is stored, never an average and never an adjusted figure. Scores on
-- screen are worked out from these rows each time, which is what lets the way they are
-- combined change later (weighting a scout by their own habits, say) without losing or
-- rewriting anything a scout entered.
--
-- Each rating is 1..10, NULL meaning that scout has not rated that category.
CREATE TABLE scout_ratings (
    entry_id         INTEGER NOT NULL REFERENCES longlist_entries(entry_id) ON DELETE CASCADE,
    scout            TEXT NOT NULL,
    possession       INTEGER,
    def_rotations    INTEGER,
    off_rotations    INTEGER,
    personality      INTEGER,
    decision_making  INTEGER,
    note             TEXT,
    updated_at       TEXT NOT NULL,
    PRIMARY KEY (entry_id, scout)
);
