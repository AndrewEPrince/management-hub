import { call } from "./bridge.js";
import { fmt, escapeHtml } from "./roster.js";
import { loadTable, renderTable, wireTable, tableOwnFranchise, tableFind, setTableFind, onColumnsChanged } from "./playertable.js";

const host = document.getElementById("players-content");

let all = [];            // the whole pool, filtered in-page
let ownFranchise = null;
let selected = null;     // rscId
let profile = null;
let loadingProfile = false;
// "table" is the spreadsheet a tier hub wants; "profile" is the one-player lookup. Both read
// the same filter set, so narrowing in one carries into the other.
let mode = "table";
let tableRows = [];
const pinned = new Set();

// Filters. Statuses start empty, meaning "no status filter" rather than "none allowed".
const filters = {
  search: "",
  statuses: new Set(),
  tiers: new Set(),
  minGames: 0,
  mineOnly: false,
  shortlistOnly: false,
  hasStats: false,
};
// When the columns are changed — shown, hidden or moved — the spreadsheet is drawn again.
// Only while it is the thing on screen: a profile has no columns to redraw.
onColumnsChanged(() => { if (mode === "table" && host.querySelector(".tb-grid")) render(); });


export async function loadPlayersView() {
  host.innerHTML = `<p class="hint">loading…</p>`;
  try {
    // The table carries everything the list needs, so one fetch serves both modes.
    tableRows = await loadTable();
    all = tableRows;
    ownFranchise = tableOwnFranchise();
  } catch (err) {
    host.innerHTML = `<p class="hint error">could not load players — ${escapeHtml(err.message)}</p>`;
    return;
  }
  if (all.length === 0) {
    host.innerHTML = `<p class="hint">No players yet — run a sync from <strong>Settings</strong>.</p>`;
    return;
  }
  if (!selected) selected = visible()[0]?.rscId ?? all[0].rscId;
  render();
  if (mode === "profile") await loadProfile();
}

function visible() {
  const q = tableFind().trim().toLowerCase();
  return all.filter((p) => {
    if (q && !p.playerName.toLowerCase().includes(q)) return false;
    if (filters.statuses.size && !filters.statuses.has(p.contractStatus ?? "")) return false;
    if (filters.tiers.size && !filters.tiers.has(p.currentTier ?? "")) return false;
    if (filters.minGames && (p.gp1 ?? 0) < filters.minGames) return false;
    if (filters.mineOnly && p.franchise !== ownFranchise) return false;
    if (filters.shortlistOnly && !p.onShortlist) return false;
    if (filters.hasStats && !p.seasonsPlayed) return false;
    return true;
  });
}

/** Counts come from the whole pool, so a chip's number doesn't move as you filter. */
function tally(key) {
  const out = new Map();
  for (const p of all) {
    const k = p[key] ?? "";
    out.set(k, (out.get(k) ?? 0) + 1);
  }
  return [...out.entries()].filter(([k]) => k).sort((a, b) => b[1] - a[1]);
}

function statusClass(status) {
  const s = (status ?? "").toLowerCase();
  if (s.startsWith("rostered")) return "rostered";
  if (s.startsWith("draft")) return "de";
  if (s.includes("free agent") || s.startsWith("perm fa")) return "fa";
  if (s.startsWith("renewed")) return "renewed";
  return "other";
}

function chip(label, count, on, attr) {
  return `<button class="pv-chip${on ? " on" : ""}" ${attr}>${escapeHtml(label)}${
    count == null ? "" : `<span class="n">${count}</span>`}</button>`;
}

function sidebar() {
  const list = visible();
  return `
    <aside class="pv-side">
      <div class="pv-filters">
        <div class="pv-chips">
          ${tally("contractStatus").map(([s, n]) =>
            chip(s, n, filters.statuses.has(s), `data-status="${escapeHtml(s)}"`)).join("")}
        </div>
        <div class="pv-chips">
          ${tally("currentTier").map(([t, n]) =>
            chip(t, n, filters.tiers.has(t), `data-tier="${escapeHtml(t)}"`)).join("")}
        </div>
        <div class="pv-chips">
          ${chip("My franchise", null, filters.mineOnly, 'data-flag="mineOnly"')}
          ${chip("On shortlist", null, filters.shortlistOnly, 'data-flag="shortlistOnly"')}
          ${chip("Has stats", null, filters.hasStats, 'data-flag="hasStats"')}
          ${chip("10+ games", null, filters.minGames === 10, 'data-flag="minGames"')}
        </div>
      </div>

      <div class="pv-count" id="pv-count">${list.length} of ${all.length}</div>
      ${pinnedPanel()}
      ${mode === "table"
        // In spreadsheet mode the table IS the list, so repeating it here is just noise —
        // the filters are what the sidebar is for.
        ? `<p class="pv-more">filters apply to the spreadsheet</p>`
        // A profile leaves the left side as it was: the filters and whoever is pinned. It used
        // to fill with every player in the pool, straight under "Pinned", which read as though
        // opening one profile had pinned them all. Stepping to the next player is the arrows
        // beside the profile; picking a different one is back in the spreadsheet.
        : `<p class="pv-more">‹ › beside the profile steps through these players</p>`}
    </aside>`;
}

/**
 * Pinned players sit under the filters and stay in the spreadsheet whatever the filters say,
 * so you can narrow to a tier and still keep the two people you are actually weighing up.
 */
function pinnedPanel() {
  const pins = all.filter((p) => pinned.has(p.rscId));
  return `
    <div class="pv-pins">
      <div class="pv-pinhead">
        <span>Pinned</span>
        ${pins.length ? `<button class="pv-clearpins" id="pv-clearpins">clear</button>` : ""}
      </div>
      ${pins.length === 0
        ? `<p class="pv-pinhint">Press ☆ on a row to keep it in view.</p>`
        : pins.map((p) => `
            <div class="pv-pin">
              <button class="pv-pinname" data-rsc="${p.rscId}" title="Open profile">${escapeHtml(p.playerName)}</button>
              <span class="pv-pinmeta">${escapeHtml(p.currentTier ?? "—")} · ${fmt(p.effectiveMmr ?? p.baseMmr)}</span>
              <button class="pv-unpin" data-unpin="${p.rscId}" title="Unpin">×</button>
            </div>`).join("")}
    </div>`;
}

/**
 * The side list in profile mode. Its rows are the SPREADSHEET's rows — one fetch serves both
 * modes — so the fields are that table's: currentTier, effectiveMmr, seasonsPlayed. Reading
 * the older list's names here (tier, currentMmr, seasons) left every row showing dashes.
 */
function listRows(list) {
  // The list holds 300 at a time. When the open player sits further down than that — they
  // were clicked in the spreadsheet, which has no such limit — the 300 shown are the ones
  // around them, so the player being looked at is always in the list.
  const LIMIT = 300;
  const at = list.findIndex((p) => p.rscId === selected);
  const start = at >= LIMIT ? Math.max(0, Math.min(at - LIMIT / 2, list.length - LIMIT)) : 0;
  const end = start + LIMIT;

  return `
    ${start > 0 ? `<p class="pv-more">${start} above — narrow the filters</p>` : ""}
    ${list.slice(start, end).map((p) => `
      <button class="pv-row${p.rscId === selected ? " sel" : ""}" data-rsc="${p.rscId}">
        <span class="pv-name">${escapeHtml(p.playerName)}</span>
        <span class="pv-mmr">${fmt(p.effectiveMmr ?? p.baseMmr)}</span>
        <span class="pv-st ${statusClass(p.contractStatus)}">${escapeHtml(shortStatus(p.contractStatus))}</span>
        <span class="pv-meta">${escapeHtml(p.currentTier ?? "—")}${p.seasonsPlayed ? ` · ${p.seasonsPlayed}s` : ""}</span>
      </button>`).join("")}
    ${list.length > end ? `<p class="pv-more">${list.length - end} more — narrow the filters</p>` : ""}
    ${list.length === 0 ? `<p class="pv-more">nothing matches</p>` : ""}`;
}

/**
 * Brings the open player into view in the side list, redrawing the list first if stepping
 * has moved past the 300 it was showing. Only the list scrolls — never the page.
 */
function showSelectedInList() {
  const box = host.querySelector("#pv-list");
  if (!box) return;
  if (!box.querySelector(".pv-row.sel")) {
    box.innerHTML = listRows(visible());
    wireRows();
  }
  const row = box.querySelector(".pv-row.sel");
  if (!row) return;
  const top = row.offsetTop - box.offsetTop;
  if (top < box.scrollTop || top + row.offsetHeight > box.scrollTop + box.clientHeight)
    box.scrollTop = Math.max(0, top - box.clientHeight / 3);
}

/**
 * Refreshes just the list. Re-rendering the whole sidebar while someone is typing replaces
 * the search input, which loses the caret — every character after the first then lands at
 * position 0 and the text comes out backwards.
 */
function refreshList() {
  const list = visible();
  host.querySelector("#pv-count").textContent = `${list.length} of ${all.length}`;

  if (mode === "table") {
    // Only the grid is replaced, so the find box keeps focus and its caret.
    const scroll = host.querySelector(".tb-scroll");
    if (scroll) {
      const staged = document.createElement("div");
      staged.innerHTML = renderTable(list, pinned);
      scroll.replaceWith(staged.querySelector(".tb-scroll"));
      host.querySelector(".tb-count").textContent = staged.querySelector(".tb-count").textContent;
      rewireGrid();
    }
    return;
  }

  const box = host.querySelector("#pv-list");
  if (box) { box.innerHTML = listRows(list); wireRows(); }
}

// ---- what a profile shows ----
//
// A profile is four sections, each made of stats. A layout can switch a whole section off
// or keep only some of its stats; with no layout set, everything shows, which is what the
// desktop app does. The keys for the chart and for typical output are the ones the profile
// data itself carries, so the two lists cannot drift from what the server sends.

const PROFILE_PARTS = [
  { key: "chart", name: "Chart against tier peers", stats: [["score_pg", "Score"], ["goals_pg", "Goals"], ["assists_pg", "Assists"],
      ["saves_pg", "Saves"], ["shots_pg", "Shots"], ["shooting_pct", "Shooting %"], ["demos_inflicted_pg", "Demos dealt"], ["demos_taken_pg", "Demos taken"]] },
  { key: "typical", name: "Typical output", stats: [["score", "Score / game"], ["goals", "Goals / game"], ["assists", "Assists / game"],
      ["saves", "Saves / game"], ["shots", "Shots / game"], ["shooting_pct", "Shooting %"], ["demos_inflicted", "Demos inflicted / game"],
      ["demos_taken", "Demos taken / game"], ["win_pct", "Win %"]] },
  { key: "trend", name: "Career trend", stats: [["mmr", "MMR"], ["score", "Score / game"], ["goals", "Goals / game"], ["assists", "Assists / game"],
      ["saves", "Saves / game"], ["shots", "Shots / game"], ["shooting", "Shooting %"], ["win", "Win %"], ["games", "Games"]] },
  { key: "seasons", name: "Season by season", stats: [["tier", "Tier"], ["team", "Team"], ["gp", "GP"], ["wl", "W–L"], ["win", "Win%"],
      ["sbv", "SBV"], ["idr", "IDR"], ["rpv", "RPV"], ["score", "Score"], ["g", "G"], ["a", "A"], ["sv", "Sv"], ["sh", "Sh%"], ["mvp", "MVP"]] },
];

let profileLayout = null;
let profileHeaderExtra = null;
const profileListeners = new Set();

/** The sections and the stats inside each, for whoever offers the choice. */
export function profileParts() {
  return PROFILE_PARTS.map((p) => ({ key: p.key, name: p.name, stats: p.stats.map(([key, label]) => ({ key, label })) }));
}

/**
 * Sets what a profile shows, or null for everything.
 *   off          sections not shown, by key
 *   stats        per section, the stats kept; a section left out keeps all of its stats
 *   fillSeasons  add a row for every season missed since the player's first
 *   fillTo       the league's current season number, so the fill runs up to now
 *   discord      false hides the Discord ID and its copy button
 *   order        per section, the order its stats are shown in (season by season only)
 *   bold         per section, stats shown bold (season by season only)
 */
export function setProfileLayout(layout) {
  profileLayout = layout && typeof layout === "object" ? layout : null;
  for (const fn of profileListeners) fn();
}

/** A host can add something to the profile's header — given the profile, returns HTML. */
export function setProfileHeaderExtra(fn) {
  profileHeaderExtra = typeof fn === "function" ? fn : null;
}

export function onProfileLayoutChanged(fn) {
  profileListeners.add(fn);
}

const partOn = (part) => !(profileLayout?.off ?? []).includes(part);
const statOn = (part, stat) => {
  const kept = profileLayout?.stats?.[part];
  return !Array.isArray(kept) || kept.includes(stat);
};

function shortStatus(s) {
  if (!s) return "—";
  return s.replace("Draft Eligible", "DE").replace("Perm FA in Waiting.", "Perm FA")
          .replace("Free Agent", "FA").replace("GM (Unsigned)", "GM");
}

/** Percentile → colour band, already direction-corrected upstream. */
function band(p) {
  if (p == null) return "";
  return p >= 70 ? "hi" : p >= 45 ? "mid" : "lo";
}

function radar(axes) {
  const R = 100;
  const n = axes.length;
  const pt = (i, r) => {
    const a = (Math.PI * 2 * i) / n - Math.PI / 2;
    return [Math.cos(a) * r, Math.sin(a) * r];
  };

  // Axes with no data are SKIPPED, not plotted at zero. Zero would say "worst in the tier"
  // when the truth is "we don't have that column for this season" — the shape would dive to
  // the centre and misrepresent the player. The polygon closes across the gap instead, and
  // the unused spoke keeps a greyed label.
  const withData = axes.map((a, i) => ({ a, i })).filter(({ a }) => a.percentile != null);

  /**
   * Where a value sits on an axis, 0 at the centre and 100 at the outer ring.
   *
   * Plotted against the tier's own spread — the outer ring is the best anyone in the tier
   * managed — rather than as a percentile rank. That change is what lets the median have a
   * shape at all: on a percentile scale the median is 50 on every axis by definition, so it
   * could only ever draw a circle, which is why the grey ring used to say nothing.
   *
   * Axes where less is better are flipped, so further out still means better everywhere and
   * the two shapes stay comparable at a glance.
   */
  const radius = (a, value) => {
    if (value == null || a.peerMax == null || a.peerMax <= 0) return null;
    const share = a.lowerIsBetter ? 1 - value / a.peerMax : value / a.peerMax;
    return Math.max(0, Math.min(100, share * 100));
  };

  // Both shapes must use the same vertices, so an axis is only plotted when BOTH have a value.
  const plotted = withData.filter(({ a }) =>
    radius(a, a.value) != null && radius(a, a.peerMedian) != null);

  const poly = (value) => plotted
    .map(({ a, i }) => pt(i, (radius(a, value(a)) / 100) * R).map((c) => c.toFixed(1)).join(","))
    .join(" ");

  const shape = plotted.length >= 3
    ? `<polygon points="${poly((a) => a.peerMedian)}" class="pv-peer" />
       <polygon points="${poly((a) => a.value)}" class="pv-me" />`
    // Two points can't enclose an area; a line at least still shows where they sit.
    : `<polyline points="${poly((a) => a.value)}" class="pv-me thin" />`;

  return `
    <svg class="pv-radar" viewBox="-190 -142 380 300" role="img" aria-label="Percentile radar">
      ${[25, 50, 75, 100].map((r) => `<circle r="${r}" class="pv-grid" />`).join("")}
      ${axes.map((a, i) => {
        const [x, y] = pt(i, R);
        return `<line x1="0" y1="0" x2="${x.toFixed(1)}" y2="${y.toFixed(1)}"
                 class="pv-spoke${a.percentile == null ? " none" : ""}" />`;
      }).join("")}
      ${shape}
      ${axes.map((a, i) => {
        const [x, y] = pt(i, R + 20);
        const anchor = x > 6 ? "start" : x < -6 ? "end" : "middle";
        // The percentile stays on the label. The shape now shows values rather than ranks, and
        // "62nd" is still the quickest way to read how a player stands in their tier.
        return `<text x="${x.toFixed(1)}" y="${(y + 3).toFixed(1)}" text-anchor="${anchor}"
                 class="pv-axis${a.percentile == null ? " none" : ""}">${escapeHtml(a.label)}${
                   a.lowerIsBetter ? ` <tspan class="pv-axisf">▼</tspan>` : ""}${
                   a.percentile == null ? "" : ` <tspan class="pv-axisn">${a.percentile}</tspan>`}</text>`;
      }).join("")}
    </svg>`;
}

function spark(series, lowerIsBetter) {
  const pts = series.filter((s) => s.v != null);
  if (pts.length < 2) {
    return `<span class="pv-nospark">${pts.length === 1 ? fmt(pts[0].v, 2) : "—"}</span>`;
  }
  const vals = pts.map((p) => p.v);
  const lo = Math.min(...vals);
  const hi = Math.max(...vals);
  const span = hi - lo || 1;
  const step = 100 / (pts.length - 1);
  const path = pts.map((p, i) => `${(i * step).toFixed(1)},${(20 - ((p.v - lo) / span) * 18).toFixed(1)}`).join(" ");

  // Rising is good, unless the stat runs the other way.
  const rising = vals[vals.length - 1] >= vals[0];
  const good = lowerIsBetter ? !rising : rising;

  return `
    <svg class="pv-spark ${good ? "up" : "down"}" viewBox="0 0 100 22" preserveAspectRatio="none">
      <polyline points="${path}" />
      <circle cx="100" cy="${(20 - ((vals[vals.length - 1] - lo) / span) * 18).toFixed(1)}" r="2.2" />
    </svg>`;
}

function careerRows(p) {
  // Oldest → newest, so a sparkline reads left to right as time.
  const chrono = [...p.seasons].reverse();
  const specs = [
    // What the league rated them at each season, from S17 on. A player in two tiers in one
    // season has two lines for it carrying the same MMR, which draws as a flat step.
    ["mmr", "MMR", (s) => s.mmr, false, 0],
    ["score", "Score / game", (s) => s.scorePg, false, 1],
    ["goals", "Goals / game", (s) => s.goalsPg, false, 2],
    ["assists", "Assists / game", (s) => s.assistsPg, false, 2],
    ["saves", "Saves / game", (s) => s.savesPg, false, 2],
    ["shots", "Shots / game", (s) => s.shotsPg, false, 2],
    ["shooting", "Shooting %", (s) => (s.shootingPct == null ? null : s.shootingPct * 100), false, 1],
    ["win", "Win %", (s) => (s.winPct == null ? null : s.winPct * 100), false, 1],
    ["games", "Games", (s) => s.gamesPlayed, false, 0],
  ].filter(([key]) => statOn("trend", key));

  return specs.map(([, label, pick, low, dp]) => {
    const series = chrono.map((s) => ({ season: s.season, v: pick(s) }));
    const latest = [...series].reverse().find((x) => x.v != null);
    return `
      <div class="pv-crow">
        <span class="pv-ck">${label}</span>
        ${spark(series, low)}
        <span class="pv-cv">${latest ? fmt(latest.v, dp) : "—"}</span>
      </div>`;
  }).join("");
}

function typicalRows(p) {
  return p.typical.filter((t) => statOn("typical", t.key)).map((t) => {
    const pct = t.key === "shooting_pct" || t.key === "win_pct";
    const value = t.value == null ? "—" : pct ? `${fmt(t.value * 100, 1)}%` : fmt(t.value, t.key === "score" ? 1 : 2);
    return `
      <div class="pv-trow${t.value == null ? " empty" : ""}">
        <span class="pv-tk">${escapeHtml(t.label)}${t.lowerIsBetter ? ` <span class="pv-flip">low = good</span>` : ""}</span>
        <span class="pv-tv">${value}</span>
        <span class="pv-tb">${escapeHtml(t.basis)}</span>
      </div>`;
  }).join("");
}

/**
 * The seasons to list, newest first. With "fill blank seasons" on, every season from the
 * player's first to the league's current one gets a row: the ones they played as they are,
 * and a marked gap for each one they missed. A gap is a fact about a career worth seeing —
 * two seasons away reads very differently from an unbroken run — and without the fill the
 * table simply closes up over it.
 */
function seasonRows(p) {
  if (!profileLayout?.fillSeasons || p.seasons.length === 0) return p.seasons;
  const played = new Map();
  for (const s of p.seasons) {
    if (!played.has(s.seasonNum)) played.set(s.seasonNum, []);
    played.get(s.seasonNum).push(s);
  }
  const nums = [...played.keys()].filter((n) => Number.isFinite(n) && n > 0);
  if (nums.length === 0) return p.seasons;
  const first = Math.min(...nums);
  const last = Math.max(Math.max(...nums), Number(profileLayout.fillTo) || 0);
  // "S27" → "S": the league's own way of writing a season, kept for the gaps.
  const prefix = String(p.seasons[0].season).replace(/\d+$/, "");
  const rows = [];
  for (let n = last; n >= first; n--) rows.push(...(played.get(n) ?? [{ gap: true, season: `${prefix}${n}` }]));
  return rows;
}

function seasonTable(p) {
  const cols = [
    ["tier", "Tier", (s) => escapeHtml(s.tier ?? "—"), "pv-tier"],
    ["team", "Team", (s) => escapeHtml(s.team ?? "—"), "pv-team"],
    ["gp", "GP", (s) => fmt(s.gamesPlayed), ""],
    ["wl", "W–L", (s) => (s.wins == null ? "—" : `${s.wins}–${s.losses ?? 0}`), ""],
    ["win", "Win%", (s) => (s.winPct == null ? "—" : `${fmt(s.winPct * 100, 1)}%`), ""],
    ["sbv", "SBV", (s) => fmt(s.sbv, 1), "pv-rate"],
    ["idr", "IDR", (s) => fmt(s.idr, 1), ""],
    ["rpv", "RPV", (s) => fmt(s.rpv, 1), ""],
    ["score", "Score", (s) => fmt(s.scorePg, 1), ""],
    ["g", "G", (s) => fmt(s.goalsPg, 2), ""],
    ["a", "A", (s) => fmt(s.assistsPg, 2), ""],
    ["sv", "Sv", (s) => fmt(s.savesPg, 2), ""],
    ["sh", "Sh%", (s) => (s.shootingPct == null ? "—" : `${fmt(s.shootingPct * 100, 1)}%`), ""],
    ["mvp", "MVP", (s) => fmt(s.mvps), ""],
  ].filter(([key]) => statOn("seasons", key));

  // A chosen order for the columns, if there is one. A column the order does not mention —
  // one added since it was saved — keeps its usual place after the ones it does.
  const order = profileLayout?.order?.seasons;
  if (Array.isArray(order)) {
    const at = (key) => { const i = order.indexOf(key); return i < 0 ? order.length : i; };
    cols.sort((a, b) => at(a[0]) - at(b[0]));
  }
  // Columns picked out to stand out, shown bold.
  const strong = new Set(profileLayout?.bold?.seasons ?? []);

  return `
    <table class="pv-seasons">
      <thead><tr>
        <th>Season</th>${cols.map(([key, label, , cls]) => `<th data-col="${key}" class="${[cls === "pv-tier" || cls === "pv-team" ? "pv-l" : "", strong.has(key) ? "pv-strong" : ""].filter(Boolean).join(" ")}">${label}</th>`).join("")}
      </tr></thead>
      <tbody>
        ${seasonRows(p).map((s) => s.gap
          ? `<tr class="pv-gap"><td>${escapeHtml(s.season)}</td><td colspan="${Math.max(1, cols.length)}">did not play</td></tr>`
          : `<tr><td>${escapeHtml(s.season)}</td>${cols.map(([key, , cell, cls]) => `<td class="${[cls, strong.has(key) ? "pv-strong" : ""].filter(Boolean).join(" ")}">${cell(s)}</td>`).join("")}</tr>`).join("")}
      </tbody>
    </table>`;
}

/**
 * The league records a Discord ID, never a username — the Members sheet has no such column
 * and resolving a snowflake to a handle needs the Discord API, which this app has no token
 * for. So the chip shows the ID and copies the MENTION (`<@id>`), which Discord itself
 * renders as the username the moment it's pasted. Same form the trade text already uses.
 */
function discordChip(discordId) {
  if (!discordId) return "";
  const id = escapeHtml(discordId);
  return `<span class="pv-dc">
    <button class="pv-dc-open" data-discord="${id}"
      title="Open their Discord profile">@${id}</button>
    <button class="pv-dc-copy" data-discord="${id}"
      title="Copy Discord mention — pastes into Discord as their @username">copy</button>
  </span>`;
}

function pane() {
  if (loadingProfile) return `<div class="pv-main"><p class="hint">loading…</p></div>`;
  if (!profile) return `<div class="pv-main"><p class="hint">Pick a player on the left.</p></div>`;

  return profileCard(profile, {
    actions: `
      <button class="pv-nav" id="pv-prev" title="Previous in the filtered list">‹</button>
      <button class="pv-nav" id="pv-next" title="Next in the filtered list">›</button>`,
  });
}

/**
 * One player's profile, on its own.
 *
 * Exported so the overlay opened from a team's squad shows exactly this — the same radar, the
 * same career trend, the same season table — rather than a second, slightly different profile
 * that would drift from this one the first time either is changed.
 *
 * <paramref name="actions"/> fills the right-hand slot of the header: list navigation in this
 * tab's pane, a close button in the overlay. Everything else is identical.
 */
export function profileCard(p, { actions = "" } = {}) {
  const noStats = p.seasons.length === 0;
  const axes = p.radar.filter((a) => statOn("chart", a.key));
  const missingAxes = axes.filter((a) => a.percentile == null).map((a) => a.label);

  const chart = !partOn("chart") ? "" : `
          <section class="pv-block">
            <h2>Against ${escapeHtml(p.radarTier ?? "")} peers · ${escapeHtml(p.radarSeason ?? "")}</h2>
            ${axes.length >= 3 ? radar(axes) : `<p class="hint quiet">Choose at least three stats for the chart.</p>`}
            <p class="pv-legend">
              <span class="pv-key me"></span> this player
              <span class="pv-key peer"></span> tier median
              <span class="pv-peers">${p.peerCount} peers with ${p.minGamesForPeers}+ games ·
                outer ring = best in the tier · <span class="pv-axisf">▼</span> lower is better</span>
            </p>
            ${missingAxes.length ? `<p class="pv-warn">No data for ${escapeHtml(missingAxes.join(", "))} —
              those columns exist only on the RPV sheet, which covers one season.</p>` : ""}
          </section>`;

  const typical = !partOn("typical") ? "" : `
          <section class="pv-block">
            <h2>Typical output</h2>
            <div class="pv-typical">${typicalRows(p)}</div>
          </section>`;

  const trend = !partOn("trend") ? "" : `
        <section class="pv-block">
          <h2>Career trend<span class="pv-note">${p.seasons.length} season${p.seasons.length === 1 ? "" : "s"}, oldest to newest</span></h2>
          <div class="pv-career">${careerRows(p)}</div>
        </section>`;

  const seasons = !partOn("seasons") ? "" : `
        <section class="pv-block">
          <h2>Season by season</h2>
          ${seasonTable(p)}
        </section>`;

  // The chart and typical output sit side by side. With only one of them shown it takes the
  // row to itself rather than leaving half of it empty.
  const top = chart && typical ? `<div class="pv-top">${chart}${typical}</div>`
    : chart || typical ? `<div class="pv-top one">${chart}${typical}</div>` : "";

  return `
    <div class="pv-main">
      <header class="pv-head">
        <h1>${escapeHtml(p.playerName)}</h1>
        <span class="pv-sub">${escapeHtml(p.tier ?? "—")}</span>
        <span class="pv-sub">${fmt(p.currentMmr)} MMR</span>
        ${p.keeperRound ? `<span class="pv-keep">R${p.keeperRound} keeper</span>` : ""}
        <span class="pv-st ${statusClass(p.contractStatus)}">${escapeHtml(p.contractStatus ?? "—")}</span>
        ${p.franchiseName ? `<span class="pv-sub">${escapeHtml(p.franchiseName)}</span>` : ""}
        ${profileLayout?.discord === false ? "" : discordChip(p.discordId)}
        ${profileHeaderExtra ? profileHeaderExtra(p) : ""}
        <span class="pv-sp"></span>
        ${actions}
      </header>

      ${noStats ? `<p class="hint quiet">No season stats for this player.</p>`
        : top || trend || seasons ? `${top}${trend}${seasons}`
        : `<p class="hint quiet">Every section of the profile is switched off.</p>`}
    </div>`;
}

/**
 * A way back to the spreadsheet, shown only while a profile is open.
 *
 * Was a pair of tabs. They were the wrong shape for how the screen is used: you arrive at a
 * profile by clicking a name in the spreadsheet, so the only move that follows is going back —
 * and a "Profile" tab you can press while already on it, or press from the spreadsheet with no
 * player chosen, is a control that does nothing half the time.
 */
function modeBar() {
  if (mode !== "profile") return "";
  return `
    <div class="pv-mode">
      <button class="pv-back" data-mode="table" title="Back to the spreadsheet">‹ Spreadsheet</button>
    </div>`;
}

function render() {
  // Both modes must produce exactly TWO children of .pv-shell, which is a two-column grid.
  // Emitting the mode bar as a third sibling wraps the profile onto a second row and leaves
  // the sidebar stretched down the whole page.
  const body = mode === "table"
    ? `<div class="pv-main tb-main">${modeBar()}${renderTable(visible(), pinned)}</div>`
    : `<div class="pv-right">${modeBar()}${pane()}</div>`;

  host.innerHTML = `<div class="pv-shell">${sidebar()}${body}</div>`;
  wire();

  if (mode === "table") {
    rewireGrid();
  }
}

/**
 * Swaps the right-hand pane only. Rebuilding the whole shell would throw away the list's
 * scroll position, which is exactly what you lose patience with when stepping through a
 * long filtered list.
 */
function renderPane() {
  const main = host.querySelector(".pv-right .pv-main");
  if (!main || mode !== "profile") { render(); return; }
  main.outerHTML = pane();
  host.querySelectorAll(".pv-row").forEach((b) =>
    b.classList.toggle("sel", b.dataset.rsc === selected));
  showSelectedInList();
  wirePane();
}

/**
 * Everything inside the profile pane. Called from both render() and renderPane(), because
 * the pane is rebuilt by each — wiring these separately in two places is how the two lists
 * drift apart and one path quietly loses a handler.
 */
function wirePane() {
  host.querySelector("#pv-prev")?.addEventListener("click", () => step(-1));
  host.querySelector("#pv-next")?.addEventListener("click", () => step(1));
  wireProfileCard(host);
}

/**
 * The controls inside a profile card — currently the Discord chip's open and copy buttons.
 *
 * Exported alongside profileCard so anywhere showing that markup gets working buttons, instead
 * of an overlay whose Discord chip silently does nothing.
 */
export function wireProfileCard(root) {
  root.querySelector(".pv-dc-open")?.addEventListener("click", async (e) => {
    const btn = e.currentTarget;
    // The host validates and builds the URL; the page only ever hands over the id. If the
    // id is malformed the host declines rather than opening something unexpected, and
    // saying so beats a button that looks like it did nothing.
    const res = await call("shell.openDiscordUser", { discordId: btn.dataset.discord })
      .catch(() => ({ opened: false }));
    if (res?.opened) return;
    const was = btn.textContent;
    btn.textContent = "couldn't open";
    setTimeout(() => { btn.textContent = was; }, 1600);
  });

  root.querySelector(".pv-dc-copy")?.addEventListener("click", async (e) => {
    const btn = e.currentTarget;
    const mention = `<@${btn.dataset.discord}>`;
    try {
      await navigator.clipboard.writeText(mention);
    } catch {
      // WebView2 denies the async clipboard when the window isn't focused; the textarea
      // route still works there.
      const ta = document.createElement("textarea");
      ta.value = mention;
      document.body.appendChild(ta);
      ta.select();
      document.execCommand("copy");
      ta.remove();
    }
    const was = btn.textContent;
    btn.textContent = "copied";
    btn.classList.add("ok");
    setTimeout(() => { btn.textContent = was; btn.classList.remove("ok"); }, 1400);
  });
}

async function loadProfile() {
  if (!selected) return;
  loadingProfile = true;
  renderPane();
  try {
    const res = await call("players.profile", { rscId: selected });
    profile = res.found ? res.profile : null;
  } catch {
    profile = null;
  }
  loadingProfile = false;
  renderPane();
}

function step(delta) {
  const list = visible();
  const at = list.findIndex((p) => p.rscId === selected);
  const next = list[Math.min(list.length - 1, Math.max(0, at + delta))];
  if (next && next.rscId !== selected) {
    selected = next.rscId;
    loadProfile();
  }
}

function tableHandlers() {
  return {
    onSort: () => render(),

    // A name in the spreadsheet is the way into the profile — the two views are one screen.
    onPick: (rscId) => { selected = rscId; mode = "profile"; render(); loadProfile(); },
    onPin: (rscId) => { togglePin(rscId); refreshList(); },
    onFind: () => refreshList(),
  };
}

function rewireGrid() {
  wireTable(host, tableHandlers());
}

function togglePin(rscId) {
  if (pinned.has(rscId)) pinned.delete(rscId); else pinned.add(rscId);
  // The sidebar panel lists the pins, so it has to keep up.
  const panel = host.querySelector(".pv-pins");
  if (panel) {
    const staged = document.createElement("div");
    staged.innerHTML = pinnedPanel();
    panel.replaceWith(staged.firstElementChild);
    wirePins();
  }
}

function wirePins() {
  host.querySelector("#pv-clearpins")?.addEventListener("click", () => {
    pinned.clear();
    render();
  });
  host.querySelectorAll(".pv-unpin").forEach((b) =>
    b.addEventListener("click", () => { togglePin(b.dataset.unpin); refreshList(); }));
  host.querySelectorAll(".pv-pinname").forEach((b) =>
    b.addEventListener("click", () => {
      selected = b.dataset.rsc;
      mode = "profile";
      render();
      loadProfile();
    }));
}

function wireRows() {
  host.querySelectorAll(".pv-row").forEach((b) =>
    b.addEventListener("click", () => {
      selected = b.dataset.rsc;
      loadProfile();
    }));
}

/** Repaints the chips in place, for the same caret-preserving reason as refreshList. */
function refreshChips() {
  host.querySelectorAll(".pv-chip[data-status]").forEach((b) =>
    b.classList.toggle("on", filters.statuses.has(b.dataset.status)));
  host.querySelectorAll(".pv-chip[data-tier]").forEach((b) =>
    b.classList.toggle("on", filters.tiers.has(b.dataset.tier)));
  host.querySelectorAll(".pv-chip[data-flag]").forEach((b) =>
    b.classList.toggle("on", b.dataset.flag === "minGames"
      ? filters.minGames === 10
      : Boolean(filters[b.dataset.flag])));
}

function wire() {
  host.querySelector("#pv-q")?.addEventListener("input", (e) => {
    filters.search = e.target.value;
    refreshList();
  });

  host.querySelectorAll(".pv-chip[data-status]").forEach((b) =>
    b.addEventListener("click", () => {
      toggle(filters.statuses, b.dataset.status);
      refreshChips();
      refreshList();
    }));

  host.querySelectorAll(".pv-chip[data-tier]").forEach((b) =>
    b.addEventListener("click", () => {
      toggle(filters.tiers, b.dataset.tier);
      refreshChips();
      refreshList();
    }));

  host.querySelectorAll(".pv-chip[data-flag]").forEach((b) =>
    b.addEventListener("click", () => {
      const f = b.dataset.flag;
      if (f === "minGames") filters.minGames = filters.minGames === 10 ? 0 : 10;
      else filters[f] = !filters[f];
      refreshChips();
      refreshList();
    }));

  wireRows();
  wirePins();

  // By data-mode rather than by class: the mode bar is a back button now, and a selector tied
  // to the old tab class would silently stop matching it.
  host.querySelectorAll(".pv-mode [data-mode]").forEach((b) =>
    b.addEventListener("click", () => {
      if (mode === b.dataset.mode) return;
      mode = b.dataset.mode;
      render();
      if (mode === "profile" && !profile) loadProfile();
    }));

  wirePane();
}

function toggle(set, value) {
  if (set.has(value)) set.delete(value); else set.add(value);
}

// A profile's layout changing redraws the open profile. Registered down here, after the
// layout's own state above has been set up: this file runs top to bottom as it loads.
onProfileLayoutChanged(() => { if (mode === "profile" && profile) renderPane(); });
