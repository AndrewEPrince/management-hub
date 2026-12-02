-- Priority stops being one of the designations and becomes a flag beside them.
--
-- "What will you do about this player" (draft, sign, do not draft) and "is this one to focus
-- on" are separate questions: a player can be a draft target AND a priority. With priority as
-- a fourth designation, marking someone a priority erased whether you meant to draft or sign
-- them.
--
-- DND stays exclusive with everything — a player you will not take is not a priority — and
-- that rule is enforced where the values are set, not here.
ALTER TABLE longlist_entries ADD COLUMN priority INTEGER NOT NULL DEFAULT 0;

-- Anyone already marked priority keeps the mark, as the flag.
UPDATE longlist_entries SET priority = 1, designation = NULL WHERE designation = 'priority';
