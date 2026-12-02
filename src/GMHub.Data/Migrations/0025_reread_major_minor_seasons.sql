-- Make the next sync re-read S6–S12, which were stored with a quarter of their players missing.
--
-- Those seasons ran two tiers under names the app did not recognise — "Major" and "Minor",
-- which became Veteran and Rival in S13. A stat row whose tier did not parse was skipped, so
-- everyone who played in either tier had no stats for those seasons (about 300 players a
-- season), and their SBV rows were kept but with no tier beside them.
--
-- The names are understood now, but a finished season is deliberately never re-read: the sync
-- skips any season it already holds. So the bad copies have to go before the good ones can
-- arrive. Everything removed here comes back from the league's own sheets on the next sync,
-- and nothing a GM typed lives in these tables.
--
-- Until that sync has run, these seasons are simply absent, which is no worse than the state
-- being repaired: the rows that matter most were already missing.

DELETE FROM player_stats WHERE season_num BETWEEN 6 AND 12;

DELETE FROM sbv_snapshots
WHERE season LIKE 'S%' AND CAST(SUBSTR(season, 2) AS INTEGER) BETWEEN 6 AND 12;

-- Standings are re-read only when their fingerprint changes, and the sheet has not changed —
-- only how it is understood has. Forgetting the fingerprint is what lets these seasons'
-- Major and Minor tables pick up a tier.
DELETE FROM app_settings
WHERE key IN ('standings_fp_S6', 'standings_fp_S7', 'standings_fp_S8', 'standings_fp_S9',
              'standings_fp_S10', 'standings_fp_S11', 'standings_fp_S12');
