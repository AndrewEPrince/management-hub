-- Two changes that go together: a tryout produces a verdict, and that verdict should be able
-- to send someone straight to the shortlist without silently deciding where they belong.

-- 1. NOT PLACED
--
-- Shortlist ranks are a contiguous 1..n with a unique index, and rank order IS the plan —
-- entries 1-4 are the planned roster. So "not yet decided where this person goes" cannot be
-- expressed as a null rank; it needs its own flag.
--
-- A newly added player is unplaced until deliberately positioned. That is the point: it turns
-- the shortlist into a queue you can work through, so you can tell whether you have actually
-- considered everyone rather than assuming appended-at-the-bottom means judged-and-ranked.
--
-- Existing entries default to placed: they were added and ordered by hand before this existed,
-- and re-queuing them would invent work that was already done.
ALTER TABLE shortlist_entries ADD COLUMN placed INTEGER NOT NULL DEFAULT 1;

-- 2. VERDICTS
--
-- The original four (priority / offer / depth / pass) were my invention, not the league's, and
-- two of them meant nothing to the person using them. Replaced with the three distinctions a
-- GM actually makes at a tryout:
--   priority — a player to focus on
--   offer    — extend an offer; only meaningful for a free agent
--   dnd      — do not draft
--
-- "pass" carried the same meaning as "dnd", so it converts. "depth" did not map onto anything
-- real, so it clears back to undecided rather than being forced into a judgement never made.
UPDATE tryout_participants SET verdict = 'dnd'  WHERE verdict = 'pass';
UPDATE tryout_participants SET verdict = NULL   WHERE verdict = 'depth';
