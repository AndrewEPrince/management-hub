-- A player may appear at most once on a given team's shortlist. Keyed on
-- COALESCE(rsc_id, player_name) so it covers both pool players (matched by RSC ID, which
-- survives a rename) and hand-typed targets that have no RSC ID yet.
-- Enforced in the schema so a duplicate can't slip in through any code path.
CREATE UNIQUE INDEX idx_shortlist_unique_player
    ON shortlist_entries(franchise_name, tier_id, COALESCE(rsc_id, player_name));
