-- The removed RosterHub sync created a team row per tier for the configured franchise,
-- with no team name (RosterHub's blocks are labelled by tier, not by team). Teams now come
-- only from the Contracts sheet's Teams tab, where every row has a real team name, so any
-- nameless row is a leftover phantom that makes a franchise look like it fields a tier it
-- doesn't.
--
-- Dependants are cleared first: roster_entries and team_caps both reference teams.team_id,
-- and roster_entries still holds rows from the last RosterHub-era sync even though nothing
-- writes to it any more (rosters now come from player_pool).

CREATE TEMPORARY TABLE phantom_teams AS
    SELECT team_id FROM teams WHERE name IS NULL OR TRIM(name) = '';

DELETE FROM roster_entries WHERE team_id IN (SELECT team_id FROM phantom_teams);
DELETE FROM team_caps WHERE team_id IN (SELECT team_id FROM phantom_teams);
DELETE FROM teams WHERE team_id IN (SELECT team_id FROM phantom_teams);

DROP TABLE phantom_teams;

-- Any remaining orphans from earlier schema churn.
DELETE FROM roster_entries WHERE team_id NOT IN (SELECT team_id FROM teams);
DELETE FROM team_caps WHERE team_id NOT IN (SELECT team_id FROM teams);
