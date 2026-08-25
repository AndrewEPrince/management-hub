-- The Tier Maker sheet ("S27 GM RSC Numbers") carries two things the Contracts sheet
-- doesn't: each player's keeper round, and their effective MMR (as distinct from base).
-- The keeper round is load-bearing for the league's keeper rule — retaining a player
-- costs a pick in that same round — so it belongs on the player pool.
ALTER TABLE player_pool ADD COLUMN keeper_round INTEGER;
ALTER TABLE player_pool ADD COLUMN effective_mmr REAL;
