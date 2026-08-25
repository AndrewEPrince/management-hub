-- The trade board is the GM's own scratchpad, not a mirror of anything. The league's
-- TradeBoardHub tab holds one franchise's board, so there is nothing league-wide to sync
-- from — and the app never writes to the sheets. That makes this app-local, keyed by
-- franchise like the shortlist and the per-team plan notes.
--
-- Rebuilt rather than altered: the original was shaped as a synced mirror (no franchise,
-- a mandatory synced_at) and never held a row.
DROP TABLE IF EXISTS trade_board_entries;

CREATE TABLE trade_board_entries (
    entry_id INTEGER PRIMARY KEY AUTOINCREMENT,
    franchise_name TEXT NOT NULL,
    tier_id INTEGER NOT NULL REFERENCES tiers(tier_id),
    -- What you intend to do. The board is read by intent, so this is the grouping.
    category TEXT NOT NULL CHECK (category IN ('trade_up','trade_down','trade_for','trade_away','players')),
    text TEXT NOT NULL,
    -- Free text, shown truncated on the card and in full in the overlay.
    note TEXT,
    rank INTEGER NOT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE INDEX idx_board_lane ON trade_board_entries(franchise_name, category, rank);
