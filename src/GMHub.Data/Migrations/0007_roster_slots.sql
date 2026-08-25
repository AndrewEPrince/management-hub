-- The roster and the shortlist are separate things. A shortlist entry is a candidate under
-- consideration; placing one in the roster is an explicit act, and a roster slot left empty
-- is meaningful information ("still deciding"), not missing data.
--
-- roster_slot: NULL = on the shortlist only; 1..4 = placed in that roster slot.
-- Modelled as a column on the same table so a player is never duplicated between the two,
-- and so notes/rank follow them when they move.

ALTER TABLE shortlist_entries ADD COLUMN roster_slot INTEGER;

-- One player per slot. Partial index so the many NULLs (shortlist-only) don't collide.
CREATE UNIQUE INDEX idx_shortlist_roster_slot
    ON shortlist_entries(franchise_name, tier_id, roster_slot)
    WHERE roster_slot IS NOT NULL;
