-- Draft-day server invitations.
--
-- App-local, like the trade board and tryouts: whether you have DM'd someone and whether they
-- turned up in your Discord is your own record, and no league sheet holds it.
--
-- `is_pick` is what separates "we drafted them just now" from "they were already on the
-- roster". Without it, switching this on mid-preseason would present every returning player as
-- a fresh pick needing a welcome message. So the first time a franchise is tracked, everyone
-- currently signed to it is recorded as a BASELINE (is_pick = 0); anyone who appears after
-- that is a genuine pick.
--
-- Keyed on rsc_id alone rather than (franchise, rsc_id): a player is drafted to one franchise,
-- and if they later move, the invite you sent still belongs to the moment you sent it.
CREATE TABLE draft_invites (
    rsc_id          TEXT PRIMARY KEY,
    franchise_name  TEXT NOT NULL,
    player_name     TEXT NOT NULL,
    tier            TEXT,
    team            TEXT,
    discord_id      TEXT,
    first_seen      TEXT NOT NULL,
    is_pick         INTEGER NOT NULL DEFAULT 1,
    invited         INTEGER NOT NULL DEFAULT 0,
    joined          INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX idx_draft_invites_franchise ON draft_invites(franchise_name, first_seen DESC);
