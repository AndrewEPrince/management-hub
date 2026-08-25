-- The earliest round you would spend on this player.
--
-- Already present in the league's own tryout notes as free text — "1st Round Keeper",
-- "2nd Round", "4th Round" — which means it is the judgement a GM actually reaches at a
-- tryout, buried in prose where nothing can sort or compare it.
--
-- Stored as the round NUMBER, so 1 is the most expensive pick you would part with and 6 the
-- cheapest. Null means undecided, which is different from "wouldn't take them" — that is what
-- the Pass verdict is for.
ALTER TABLE tryout_participants ADD COLUMN target_round INTEGER;
