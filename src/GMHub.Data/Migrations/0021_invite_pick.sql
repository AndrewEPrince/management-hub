-- Which pick each player was taken with.
--
-- The Draft Layout's Picks tab lists every SLOT but never records who was selected with it —
-- only keeper picks name a player. The mapping from pick to player lives in the franchise's own
-- Draft Planner ("Draft Board Data"), which carries RSC ID, tier, round and pick together.
--
-- That also makes it a better source for the invite list than watching the roster change:
-- it states outright which players this franchise drafted, so the app no longer has to infer a
-- pick from someone appearing on the roster — which cannot tell a draft pick from a free-agent
-- signing, and cannot see anything at all if the draft ran before tracking was switched on.
ALTER TABLE draft_invites ADD COLUMN round INTEGER;
ALTER TABLE draft_invites ADD COLUMN pick INTEGER;
