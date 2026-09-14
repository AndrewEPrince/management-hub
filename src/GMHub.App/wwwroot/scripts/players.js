import { call } from "./bridge.js";
import { fmt, escapeHtml } from "./roster.js";
import { loadTable, renderTable, wireTable, tableOwnFranchise, tableFind, setTableFind } from "./playertable.js";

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
        : `<div class="pv-list" id="pv-list">${listRows(list)}</div>`}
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

function listRows(list) {
  return `
    ${list.slice(0, 300).map((p) => `
      <button class="pv-row${p.rscId === selected ? " sel" : ""}" data-rsc="${p.rscId}">
        <span class="pv-name">${escapeHtml(p.playerName)}</span>
        <span class="pv-mmr">${fmt(p.currentMmr)}</span>
        <span class="pv-st ${statusClass(p.contractStatus)}">${escapeHtml(shortStatus(p.contractStatus))}</span>
        <span class="pv-meta">${escapeHtml(p.tier ?? "—")}${p.seasons ? ` · ${p.seasons}s` : ""}</span>
      </button>`).join("")}
    ${list.length > 300 ? `<p class="pv-more">${list.length - 300} more — narrow the filters</p>` : ""}
    ${list.length === 0 ? `<p class="pv-more">nothing matches</p>` : ""}`;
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
    ["Score / game", (s) => s.scorePg, false, 1],
    ["Goals / game", (s) => s.goalsPg, false, 2],
    ["Assists / game", (s) => s.assistsPg, false, 2],
    ["Saves / game", (s) => s.savesPg, false, 2],
    ["Shots / game", (s) => s.shotsPg, false, 2],
    ["Shooting %", (s) => (s.shootingPct == null ? null : s.shootingPct * 100), false, 1],
    ["Win %", (s) => (s.winPct == null ? null : s.winPct * 100), false, 1],
    ["Games", (s) => s.gamesPlayed, false, 0],
  ];

  return specs.map(([label, pick, low, dp]) => {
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
  return p.typical.map((t) => {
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

function seasonTable(p) {
  return `
    <table class="pv-seasons">
      <thead><tr>
        <th>Season</th><th>Tier</th><th>Team</th><th>GP</th><th>W–L</th><th>Win%</th>
        <th>Score</th><th>G</th><th>A</th><th>Sv</th><th>Sh%</th><th>MVP</th>
      </tr></thead>
      <tbody>
        ${p.seasons.map((s) => `
          <tr>
            <td>${escapeHtml(s.season)}</td>
            <td>${escapeHtml(s.tier ?? "—")}</td>
            <td class="pv-team">${escapeHtml(s.team ?? "—")}</td>
            <td>${fmt(s.gamesPlayed)}</td>
            <td>${s.wins == null ? "—" : `${s.wins}–${s.losses ?? 0}`}</td>
            <td>${s.winPct == null ? "—" : `${fmt(s.winPct * 100, 1)}%`}</td>
            <td>${fmt(s.scorePg, 1)}</td>
            <td>${fmt(s.goalsPg, 2)}</td>
            <td>${fmt(s.assistsPg, 2)}</td>
            <td>${fmt(s.savesPg, 2)}</td>
            <td>${s.shootingPct == null ? "—" : `${fmt(s.shootingPct * 100, 1)}%`}</td>
            <td>${fmt(s.mvps)}</td>
          </tr>`).join("")}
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
  const missingAxes = p.radar.filter((a) => a.percentile == null).map((a) => a.label);

  return `
    <div class="pv-main">
      <header class="pv-head">
        <h1>${escapeHtml(p.playerName)}</h1>
        <span class="pv-sub">${escapeHtml(p.tier ?? "—")}</span>
        <span class="pv-sub">${fmt(p.currentMmr)} MMR</span>
        ${p.keeperRound ? `<span class="pv-keep">R${p.keeperRound} keeper</span>` : ""}
        <span class="pv-st ${statusClass(p.contractStatus)}">${escapeHtml(p.contractStatus ?? "—")}</span>
        ${p.franchiseName ? `<span class="pv-sub">${escapeHtml(p.franchiseName)}</span>` : ""}
        ${discordChip(p.discordId)}
        <span class="pv-sp"></span>
        ${actions}
      </header>

      ${noStats ? `<p class="hint quiet">No season stats for this player.</p>` : `
        <div class="pv-top">
          <section class="pv-block">
            <h2>Against ${escapeHtml(p.radarTier ?? "")} peers · ${escapeHtml(p.radarSeason ?? "")}</h2>
            ${radar(p.radar)}
            <p class="pv-legend">
              <span class="pv-key me"></span> this player
              <span class="pv-key peer"></span> tier median
              <span class="pv-peers">${p.peerCount} peers with ${p.minGamesForPeers}+ games ·
                outer ring = best in the tier · <span class="pv-axisf">▼</span> lower is better</span>
            </p>
            ${missingAxes.length ? `<p class="pv-warn">No data for ${escapeHtml(missingAxes.join(", "))} —
              those columns exist only on the RPV sheet, which covers one season.</p>` : ""}
          </section>

          <section class="pv-block">
            <h2>Typical output</h2>
            <div class="pv-typical">${typicalRows(p)}</div>
          </section>
        </div>

        <section class="pv-block">
          <h2>Career trend<span class="pv-note">${p.seasons.length} season${p.seasons.length === 1 ? "" : "s"}, oldest to newest</span></h2>
          <div class="pv-career">${careerRows(p)}</div>
        </section>

        <section class="pv-block">
          <h2>Season by season</h2>
          ${seasonTable(p)}
        </section>`}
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
