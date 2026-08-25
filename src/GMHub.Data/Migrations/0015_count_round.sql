-- The league's tier hubs show COUNT and KEEPER side by side, so both are stored. Count is
-- positional (top N by MMR in an N-team tier); Keeper is the round a pick must come from to
-- retain the player. Only Keeper is ever enforced — see TierMakerMapper's class comment.
ALTER TABLE player_pool ADD COLUMN count_round INTEGER;
