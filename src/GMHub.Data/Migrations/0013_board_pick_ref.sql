-- Entries added by picking from your inventory remember WHICH pick they are, not just the
-- text that was rendered for the card. Deliberately round + overall number rather than
-- pick_id: the futures and picks tables are wholly replaced on every sync, so pick_id is
-- reassigned each time and would dangle within minutes.
--
-- Both nullable, because plenty of real board entries aren't a single pick — "2x 4th -> 3rd",
-- or a round you want but don't own.
ALTER TABLE trade_board_entries ADD COLUMN round INTEGER;
ALTER TABLE trade_board_entries ADD COLUMN overall_number INTEGER;
