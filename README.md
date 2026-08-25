# GM Hub

A Windows desktop tool for running a franchise in an RSC-style Rocket League league — roster
planning, trades, tryouts, the draft, and season history — built on top of the league's own
Google Sheets rather than replacing them.

The sheets stay the source of truth. GM Hub only ever **reads** them, mirrors what it needs
into a local SQLite database, and does its own thinking on top. Nothing it does can damage a
league sheet.

## What it does

| | |
|---|---|
| **Roster Planner** | Per-tier squads against the MMR cap, keeper rounds, SBV and prior tier, a ranked shortlist with a triage queue, and a free-text plan per team. |
| **Trade** | Every pick both sides own, laid out by tier, with keeper-shortfall highlighting. Builds the committee message as you select, pinging players by Discord ID. Futures included. |
| **Trade Board** | What you're shopping, by intent, per tier. |
| **Players** | The whole pool as a filterable spreadsheet, plus a profile per player: percentile playstyle chart, typical output, career trend, season-by-season. |
| **Season** | Standings for every season held, per tier, plus match-by-match schedules. |
| **Tryouts** | A session runner that deals every rotation for you, records series scores, and keeps scouting notes, a verdict and a target round per player. |
| **Draft** | Your shortlist live during a draft — struck through when someone else takes them, green when you do. |
| **Invites** | Draft-day welcome messages from a template, with Discord links and invite tracking. |

## Building

Requires the .NET 8 SDK.

```
dotnet build GMHub.sln
dotnet test src/GMHub.Tests/GMHub.Tests.csproj
```

To produce a release build:

```
.\build-alpha.ps1                            # exe only
.\build-alpha.ps1 -IncludeSeed               # with a starting database
```

Builds are Authenticode-signed when a certificate exists — see `tools/new-signing-cert.ps1`.
Signing does not remove the first-run SmartScreen prompt (the certificate is self-signed), but
it ties every release to one identity so reputation accumulates, and lets anyone verify a build
is unmodified.

## Google access

Sync uses a **service account** with read-only Sheets and Drive scope, so there is no browser
consent flow and no token to refresh. The service account's address must be shared as a Viewer
on each source spreadsheet.

**No credential is committed to this repository, and none ever should be.** `.gitignore` blocks
`service-account*.json`, `*.pfx` and the `artifacts/` directory for that reason. A key that
reaches a public commit is compromised permanently, whether or not the commit is later removed.

## Layout

```
src/GMHub.App      WPF shell hosting WebView2; all UI is plain HTML/CSS/ES modules in wwwroot
src/GMHub.Core     Domain models and rules — no I/O
src/GMHub.Data     SQLite access, repositories, versioned migrations
src/GMHub.Sync     Google Sheets client and one mapper per source tab
src/GMHub.Tests    xUnit
tools/             Smoke-test CLI and the signing-certificate script
```

Columns are located by **header name**, never by position: the league's sheets span twenty-odd
seasons built by different people, and the layouts drift. Anything a header does not name comes
back null rather than being read out of the wrong column.
