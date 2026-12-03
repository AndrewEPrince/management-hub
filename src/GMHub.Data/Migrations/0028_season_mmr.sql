-- A player's MMR in each past season, for the MMR line in a profile's career trend.
--
-- The hub only ever held each player's MMR as it is today. The league does keep what it was:
-- every season's RPV sheet has a "Contracts" tab with the MMR players carried that season,
-- from S17 onward. One row per player per season; a season is read once, except the newest,
-- whose MMR still moves and is read again on every sync.
CREATE TABLE player_season_mmr (
    rsc_id     TEXT NOT NULL,
    season     TEXT NOT NULL,
    mmr        REAL NOT NULL,
    synced_at  TEXT NOT NULL,
    PRIMARY KEY (rsc_id, season)
);
