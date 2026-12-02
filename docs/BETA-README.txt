GM HUB - beta
=============

WHAT IT IS
  A desktop tool for planning rosters, keepers and trades. It reads the league
  sheets and keeps its own local copy so everything is instant. It never writes
  to the sheets - nothing you do in here can damage them.


SETUP
  1. Unzip the whole folder somewhere (Desktop is fine). Keep the two files
     together.
  2. Run GMHub.App.exe.

     Windows will probably say "Windows protected your PC". Click "More info",
     then "Run anyway".

     The build IS signed - Properties > Digital Signatures will show
     "GM Hub (Tyrants of the Sea)" - but it's signed with my own certificate
     rather than a purchased one, so Windows doesn't recognise it yet. That
     warning fades as more of you download and run it.

     If you want Windows to stop flagging it (optional):
       - Right-click GM-Hub-publisher.cer > Install Certificate
       - Choose "Current User", then "Place all certificates in the following
         store" > Browse > "Trusted Root Certification Authorities"
       - Windows will ask you to confirm. That prompt is correct and you should
         read it: you're telling your machine to trust anything I sign.

     After that, Properties > Digital Signatures reports the signature as valid,
     and you can check any future build really came from me and wasn't tampered
     with on the way.

  3. The league already comes loaded, so there's only one thing to do: go to
     Settings, pick your franchise from the dropdown, and press Save.

  4. Roster Planner should now show your tiers down the left.


AFTER THAT
  It syncs on its own - once when you open it, then roughly every 10 minutes.
  The status bar at the top tells you where it is ("syncing..." / "synced 4 min
  ago"). You never have to press anything.

  There is still a Sync now button in Settings if you want to force it, and a
  "Sync automatically" tick you can turn off if you would rather it left the
  network alone.

  A sync takes 30-60 seconds. Finished seasons' SBV never changes, so it is not
  re-read - only the current season and anything new.


WHAT WORKS
  Roster Planner  - per-tier squads, cap and MMR, keeper rounds, SBV and prior
                    tier (with the season each came from), a shortlist you can
                    reorder, and a free-text plan per team.
  Trade           - every pick both sides own, laid out by tier. Yellow means
                    the pick is free for you AND the other side is short a pick
                    for a keeper in that round. Click to build a trade; the
                    committee message writes itself as you go, with players
                    pinged by Discord ID.

                    Futures are behind a toggle. They are built from the league
                    rule that everyone gets rounds 1-5 per tier, then adjusted
                    by the verified trades in the S28 futures sheet - so they
                    show next season, not last season's leftovers.

                    Players can go in a trade too: search either roster, and set
                    your own value on each one (the league has no player
                    formula, so that number is yours).

  Trade Board     - what you're shopping, by intent (trade up / down / for /
                    away / players), per tier. Click an entry for its notes.
  Players         - the whole pool as a spreadsheet, laid out like the league's
                    tier hubs, with filters, pinning and an optional red-to-green
                    colour scale. Click any name for a full profile: percentile
                    playstyle chart, typical output, career trend, season by
                    season, and their Discord (click to open, or copy the ping).
  Season          - standings for all 23 seasons held, per tier, plus each team's
                    match-by-match schedule. Toggle to "My franchise" to see all
                    your teams and where they sit in their tier.
  Tryouts         - a session runner. Add the players, and it deals every
                    rotation for you (six players = all ten distinct 3v3 splits;
                    twelve or more runs two lobbies at once). Type the series
                    score, and win totals work themselves out. Notes, a verdict,
                    and the earliest round you'd spend on each player.
  Scouting card   - click a name in Roster Planner: tryout notes, the round you'd
                    take them, playstyle, and season history in one place. Flags
                    when keeping someone costs a dearer pick than you priced them.
  Longlist        - under Roster Planner, beside Teams. Everyone you're watching,
                    per tier, as cards. Scout a player from 1 to 10 on possession,
                    defensive rotations, offensive rotations, personality and
                    decision making, with a note, and their past seasons beside
                    the sliders. Mark them Priority, Draft, Sign or DND, then
                    send them to the shortlist - the ratings and note go along.
                    Anyone you add to a tryout lands here on their own.
  Discord sign-in - top right. Optional. Sign in once and it stays signed in
                    until you log out. It only asks Discord who you are.
  Updates         - the app checks for a new version when it opens and installs
                    it in one click. Your Google key and your data are left alone.
  Off season      - a tick in Settings. On: tiers, MMR and keeper rounds come from
                    the Tier Maker. Off: they come from Contracts.


WHAT ISN'T BUILT YET
  - Playoff picture


KNOWN ROUGH EDGES
  - The S5 SBV sheet has no RSC ID column, so it's skipped every sync. You'll
    see a warning about it. It's expected.
  - Picks past round 6 count as 0 in the trade balance, because the league's own
    value curve stops there.
  - Two players aren't in the member registry, so they show as a plain name in a
    trade message instead of a Discord ping.
  - Futures trades that aren't ticked as Verified in the sheet aren't applied.
    The sync says how many are waiting.


WHAT I WANT FROM YOU
  Anything that's wrong, confusing, or slower than doing it in the sheet. In
  particular:
    - do the keeper rounds match what you'd expect for your own players?
    - does the yellow highlighting point at picks you'd actually want?
    - is the trade message correct enough to paste straight into Discord?


WHERE YOUR DATA LIVES
  %LOCALAPPDATA%\GMHub    (paste that into Explorer's address bar)

  gmhub.db holds the local copy plus your shortlists, planned lineups and notes.
  Delete that folder to start completely fresh. Your plans are NOT in the
  sheets, so that's the one thing a reset loses.
