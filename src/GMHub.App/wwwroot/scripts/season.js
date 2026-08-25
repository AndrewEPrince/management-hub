import { call } from "./bridge.js";
import { fmt, escapeHtml } from "./roster.js";

/**
 * Standings and schedule.
 *
 * One split: a list of teams on the left, the selected team's season on the right. The toggle
 * only changes what the left list holds — a whole tier's table, or this franchise's teams
 * across every tier it fields. The right pane is identical either way, so clicking a team
 * always means the same thing.
 */

let host = null;
let data = null;          // the last season.get response
let scope = "league";     // "league" | "mine"
let selected = null;      // { tier, team }
let matches = null;
let loadingMatches = false;

/**
 * Also the post-sync refresh. Re-entering keeps the season and tier you were on rather than
 * snapping back to the newest — a sync landing while you read S24 shouldn't move you.
 */
export async function loadSeasonView() {
  host = document.getElementById("season-content");
  if (!host) return;
  await (data
    ? load({ season: data.season, tier: data.tier, keep: true })
    : load());
}

async function load({ season, tier, keep = false } = {}) {
  try {
    // Season omitted means "newest held" — the host decides, so a new season appearing in the
    // sheet folder brings the view forward without anything here needing to know about it.
    data = await call("season.get", { ...(season ? { season } : {}), ...(tier ? { tier } : {}) });
  } catch (err) {
    host.innerHTML = `<p class="hint error">could not load standings — ${escapeHtml(err.message)}</p>`;
    return;
  }

  if (!data?.seasons?.length) {
    host.innerHTML = `<p class="hint">No standings yet — run a sync from <strong>Settings</strong>.</p>`;
    return;
  }

  if (!keep || !stillValid()) {
    selected = defaultTeam();
    matches = null;
  }
  render();
  if (selected) loadMatches();
}

/** A team picked before a sync may not exist afterwards (relegation, a renamed team). */
function stillValid() {
  if (!selected) return false;
  return list().some((r) => r.team === selected.team && r.tier === selected.tier);
}

function defaultTeam() {
  const rows = list();
  if (!rows.length) return null;
  // Prefer one of your own teams, so the pane opens on something you care about.
  const mine = rows.find((r) => r.isMine) ?? rows[0];
  return { tier: mine.tier, team: mine.team };
}

function list() {
  if (!data) return [];
  return scope === "mine" ? (data.mine ?? []) : (data.rows ?? []);
}

function scheduleAvailable() {
  return (data?.scheduleSeasons ?? []).includes(data?.season);
}

// ---- render ----

function render() {
  const rows = list();
  host.innerHTML = `
    <div class="sn-bar">
      <div class="sn-scope">
        <button class="pv-tab${scope === "league" ? " on" : ""}" data-scope="league">League</button>
        <button class="pv-tab${scope === "mine" ? " on" : ""}" data-scope="mine">My franchise</button>
      </div>
      ${scope === "league" ? tierPicker() : ""}
      <span class="sn-sp"></span>
      ${data.ownFranchise ? `<span class="sn-own">${escapeHtml(data.ownFranchise)}</span>` : ""}
      ${seasonPicker()}
    </div>

    <div class="sn-split">
      <div class="sn-left">${scope === "mine" ? mineTable(rows) : leagueTable(rows)}</div>
      <div class="sn-right">${pane()}</div>
    </div>`;
  wire();
}

function seasonPicker() {
  return `<select id="sn-season" class="sn-select" title="Season">
    ${data.seasons.map((s) => `
      <option value="${escapeHtml(s)}" ${s === data.season ? "selected" : ""}>${escapeHtml(s)}</option>`).join("")}
  </select>`;
}

function tierPicker() {
  const tiers = data.tiers ?? [];
  if (!tiers.length) return "";
  return `<select id="sn-tier" class="sn-select" title="Tier">
    ${tiers.map((t) => `
      <option value="${escapeHtml(t)}" ${t === data.tier ? "selected" : ""}>${escapeHtml(t)}</option>`).join("")}
  </select>`;
}

/** The whole tier, ranked. */
function leagueTable(rows) {
  if (!rows.length) return `<p class="hint">Nothing for this season.</p>`;
  return `
    <div class="sn-tbl league">
      <div class="h r">#</div><div class="h">Team</div><div class="h">Franchise</div>
      <div class="h r">W–L</div><div class="h r">Win%</div>
      ${rows.map((r) => `
        <button class="sn-row${cls(r)}" data-tier="${escapeHtml(r.tier ?? "")}" data-team="${escapeHtml(r.team)}">
          <span class="c r dim">${r.rank}</span>
          <span class="c tm">${escapeHtml(r.team)}${r.isMine ? ` <i class="sn-star">★</i>` : ""}</span>
          <span class="c dim ell">${escapeHtml(r.franchise ?? "—")}</span>
          <span class="c r wl">${record(r)}</span>
          <span class="c r">${pct(r.winPct)}</span>
        </button>`).join("")}
    </div>`;
}

/** This franchise's teams, one per tier, with where each sits in its own tier. */
function mineTable(rows) {
  if (!data.ownFranchise)
    return `<p class="hint">Set your franchise in <strong>Settings</strong> to use this view.</p>`;
  if (!rows.length) return `<p class="hint">No teams for ${escapeHtml(data.season)}.</p>`;

  const w = rows.reduce((n, r) => n + (r.wins ?? 0), 0);
  const l = rows.reduce((n, r) => n + (r.losses ?? 0), 0);

  return `
    <div class="sn-tbl mine">
      <div class="h">Tier</div><div class="h">Team</div>
      <div class="h r">W–L</div><div class="h r">Win%</div><div class="h r">Rank</div>
      ${rows.map((r) => `
        <button class="sn-row${cls(r)}" data-tier="${escapeHtml(r.tier ?? "")}" data-team="${escapeHtml(r.team)}">
          <span class="c tier">${escapeHtml(r.tier ?? "—")}</span>
          <span class="c tm">${escapeHtml(r.team)}</span>
          <span class="c r wl">${record(r)}</span>
          <span class="c r">${pct(r.winPct)}</span>
          <span class="c r dim">${r.rank}<span class="of"> of ${r.tierSize}</span></span>
        </button>`).join("")}
    </div>
    <p class="sn-tot">${rows.length} teams · <strong>${w}–${l}</strong> overall</p>`;
}

function cls(r) {
  const sel = selected && r.team === selected.team && r.tier === selected.tier ? " sel" : "";
  return `${r.isMine ? " own" : ""}${sel}`;
}

function record(r) {
  if (r.wins == null && r.losses == null) return "—";
  return `${r.wins ?? 0}–${r.losses ?? 0}`;
}

function pct(v) {
  return v == null ? "—" : `${fmt(v * 100, 1)}%`;
}

function pane() {
  if (!selected) return `<p class="hint">Pick a team on the left.</p>`;

  const row = list().find((r) => r.team === selected.team && r.tier === selected.tier);
  const head = `
    <header class="sn-head">
      <h1>${escapeHtml(selected.team)}</h1>
      <span class="sn-meta">${escapeHtml(selected.tier ?? "")}${row?.conference ? ` · ${escapeHtml(row.conference)}` : ""}${
        row?.division ? ` · ${escapeHtml(row.division)}` : ""}</span>
      ${row ? `<span class="sn-meta">${row.rank} of ${row.tierSize}</span>` : ""}
      <span class="sn-sp"></span>
      <span class="sn-meta">${escapeHtml(data.season)}</span>
    </header>`;

  if (loadingMatches) return `${head}<p class="hint">loading…</p>`;

  if (!scheduleAvailable())
    return `${head}<p class="hint quiet">No schedule for ${escapeHtml(data.season)} — the match log
      only exists on recent season sheets. Standings above are still complete.</p>`;

  if (!matches?.length)
    return `${head}<p class="hint quiet">No matches recorded for this team.</p>`;

  const g = matches.reduce((a, m) => a + (m.goalsFor ?? 0), 0);
  const ga = matches.reduce((a, m) => a + (m.goalsAgainst ?? 0), 0);
  const w = matches.reduce((a, m) => a + m.wins, 0);
  const l = matches.reduce((a, m) => a + m.losses, 0);

  return `
    ${head}
    <div class="sn-sched">
      ${matches.map((m) => `
        <div class="sn-m">
          <span class="mno">M${m.matchNumber}</span>
          <span class="opp ell">${escapeHtml(m.opponent)}</span>
          <span class="ofr ell">${escapeHtml(m.opponentFranchise ?? "")}</span>
          <span class="res ${m.wins > m.losses ? "w" : m.wins < m.losses ? "l" : "d"}">${m.wins}–${m.losses}</span>
          <span class="gls">${m.goalsFor ?? "—"} / ${m.goalsAgainst ?? "—"}</span>
        </div>`).join("")}
    </div>
    <p class="sn-tot">${matches.length} matches · <strong>${w}–${l}</strong> games · goals <strong>${g} / ${ga}</strong></p>`;
}

// ---- wiring ----

function wire() {
  host.querySelectorAll("[data-scope]").forEach((b) =>
    b.addEventListener("click", () => {
      if (scope === b.dataset.scope) return;
      scope = b.dataset.scope;
      // The team you were on may not be in the other list, so fall back rather than blanking.
      if (!stillValid()) { selected = defaultTeam(); matches = null; }
      render();
      if (selected) loadMatches();
    }));

  host.querySelector("#sn-season")?.addEventListener("change", (e) =>
    load({ season: e.target.value }));

  host.querySelector("#sn-tier")?.addEventListener("change", (e) =>
    load({ season: data.season, tier: e.target.value }));

  host.querySelectorAll(".sn-row").forEach((b) =>
    b.addEventListener("click", () => {
      selected = { tier: b.dataset.tier, team: b.dataset.team };
      matches = null;
      // Only the right pane changes, so the left list keeps its scroll position.
      renderPane();
      loadMatches();
    }));
}

function renderPane() {
  const right = host.querySelector(".sn-right");
  if (!right) { render(); return; }
  right.innerHTML = pane();
  host.querySelectorAll(".sn-row").forEach((b) =>
    b.classList.toggle("sel", b.dataset.team === selected?.team && b.dataset.tier === selected?.tier));
}

async function loadMatches() {
  if (!selected || !scheduleAvailable()) { renderPane(); return; }
  loadingMatches = true;
  renderPane();
  try {
    const res = await call("season.schedule", {
      season: data.season, tier: selected.tier, team: selected.team
    });
    matches = res.matches ?? [];
  } catch {
    matches = [];
  }
  loadingMatches = false;
  renderPane();
}
