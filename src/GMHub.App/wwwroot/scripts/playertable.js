import { call } from "./bridge.js";
import { fmt, escapeHtml } from "./roster.js";

/**
 * The spreadsheet view of the pool — the shape a tier hub wants, where you're comparing forty
 * players at once rather than studying one.
 *
 * The columns replicate the league's own tier hubs, so this reads the way the sheet a GM
 * already knows reads.
 */

let rows = [];
let ownFranchise = null;
let sortKey = "effectiveMmr";
let sortDesc = true;
let heat = false;

// The league's own tier hubs (PremHub / MasterHub / EliteHub …) in the same order, so a GM
// reading this recognises it immediately. The last three season blocks are the point of the
// layout: a keeper decision is about trajectory, not a single number.
/**
 * `heat` names the pool a column is scaled against, so columns holding the same unit share
 * one scale and stay comparable — the three season SBV columns on one scale is the point of
 * that layout: a player's shading going red → green across them reads as improvement, which
 * three independent per-column scales would hide.
 *
 * Only the performance columns carry `heat`. Identity and roster columns — name, tier, MMR,
 * franchise, contract, Cnt, Kpr — stay plain: shading them adds colour without adding
 * information, and for the two round columns it would actively mislead, since round 1 is the
 * strongest player and a low-is-red scale would paint every elite keeper red.
 */
const COLS = [
  { key: "pin", label: "", kind: "pin", w: "26px" },
  { key: "playerName", label: "Name", kind: "text", w: "minmax(130px,1.4fr)" },
  { key: "baseMmr", label: "Base", kind: "num", dp: 0, w: "52px" },
  { key: "effectiveMmr", label: "Eff", kind: "num", dp: 0, w: "52px" },
  { key: "currentTier", label: "Current tier", kind: "text", w: "88px" },
  { key: "countRound", label: "Cnt", kind: "num", dp: 0, w: "40px" },
  { key: "keeperRound", label: "Kpr", kind: "num", dp: 0, w: "40px" },
  { key: "franchise", label: "Franchise", kind: "text", w: "minmax(110px,1fr)" },
  { key: "contractStatus", label: "Contract", kind: "text", w: "minmax(96px,1fr)" },
  { key: "seasonsPlayed", label: "Szns", kind: "num", dp: 0, w: "46px", heat: "szns" },
  { key: "careerWinPct", label: "Career W%", kind: "pct", dp: 2, w: "72px", heat: "cwin" },
  { key: "careerSbv", label: "Career SBV", kind: "num", dp: 1, w: "74px", heat: "csbv" },

  { key: "latest1", label: "Latest tier", kind: "text", w: "104px", group: "s1" },
  { key: "sbv1", label: "SBV", kind: "num", dp: 1, w: "52px", group: "s1", heat: "sbv" },
  { key: "gp1", label: "GP", kind: "num", dp: 0, w: "42px", group: "s1", heat: "gp" },

  { key: "latest2", label: "2nd tier", kind: "text", w: "104px", group: "s2" },
  { key: "sbv2", label: "SBV", kind: "num", dp: 1, w: "52px", group: "s2", heat: "sbv" },
  { key: "gp2", label: "GP", kind: "num", dp: 0, w: "42px", group: "s2", heat: "gp" },

  { key: "latest3", label: "3rd tier", kind: "text", w: "104px", group: "s3" },
  { key: "sbv3", label: "SBV", kind: "num", dp: 1, w: "52px", group: "s3", heat: "sbv" },
  { key: "gp3", label: "GP", kind: "num", dp: 0, w: "42px", group: "s3", heat: "gp" },
];

/**
 * Red → amber → green. Interpolating red straight to green passes through muddy grey at the
 * midpoint, which reads as "no data" rather than "middling", so the ramp goes via amber the
 * way a spreadsheet colour scale does. These are the app's own three semantic colours.
 */
const RAMP = [[217, 95, 104], [211, 161, 63], [79, 174, 127]];

/** Tint, not fill — the dark surface shows through so the numbers stay readable. */
const TINT = 0.45;

function rampColor(t) {
  const c = Math.min(1, Math.max(0, t));
  const lower = c < 0.5;
  const from = RAMP[lower ? 0 : 1];
  const to = RAMP[lower ? 1 : 2];
  const f = lower ? c * 2 : (c - 0.5) * 2;
  const at = (i) => Math.round(from[i] + (to[i] - from[i]) * f);
  return `rgba(${at(0)},${at(1)},${at(2)},${TINT})`;
}

/**
 * Min/max per pool over the rows actually on screen, so narrowing to one tier rescales the
 * shading to that tier. A pool-wide scale would leave a Legend-only view almost uniformly
 * green, which tells you nothing about the players in front of you.
 */
function heatPools(body) {
  const pools = {};
  for (const col of COLS) {
    if (!col.heat) continue;
    for (const r of body) {
      const v = r[col.key];
      if (typeof v !== "number" || !Number.isFinite(v)) continue;
      const p = (pools[col.heat] ??= { min: v, max: v });
      if (v < p.min) p.min = v;
      if (v > p.max) p.max = v;
    }
  }
  return pools;
}

function heatStyle(row, col, pools) {
  if (!heat || !col.heat) return "";
  const pool = pools[col.heat];
  const v = row[col.key];
  if (!pool || typeof v !== "number" || !Number.isFinite(v)) return "";
  // Every value in the pool identical means there is no ranking to show; shading it anywhere
  // but the middle would invent one.
  const t = pool.max === pool.min ? 0.5 : (v - pool.min) / (pool.max - pool.min);
  return ` style="background:${rampColor(t)}"`;
}

export async function loadTable() {
  const data = await call("players.table");
  const withSeason = (tier, szn) => (tier || szn ? `${tier ?? "—"}${szn ? ` (${szn})` : ""}` : null);
  rows = data.rows.map((r) => ({
    ...r,
    // Derived once, so sorting and rendering agree on the same value.
    latest1: withSeason(r.tier1, r.season1),
    latest2: withSeason(r.tier2, r.season2),
    latest3: withSeason(r.tier3, r.season3),
    // The league's sheet writes "NEW" for a player with no history at all.
    isNew: !r.seasonsPlayed && !r.season1,
  }));
  ownFranchise = data.ownFranchise;
  return rows;
}

export function tableOwnFranchise() { return ownFranchise; }

function value(row, key) {
  return row[key];
}

function sorted(list) {
  const col = COLS.find((c) => c.key === sortKey);
  // A sort key that matches no column would silently sort by undefined, leaving the grid in
  // whatever order the query returned while a header claims to be active.
  if (!col) { sortKey = "effectiveMmr"; sortDesc = true; }
  const numeric = (col ?? COLS.find((c) => c.key === sortKey)).kind !== "text";
  return [...list].sort((a, b) => {
    const x = value(a, sortKey);
    const y = value(b, sortKey);
    // Blanks always sort to the bottom, whichever direction — an empty cell isn't a low score.
    if (x == null && y == null) return 0;
    if (x == null) return 1;
    if (y == null) return -1;
    const cmp = numeric ? x - y : String(x).localeCompare(String(y));
    return sortDesc ? -cmp : cmp;
  });
}

function cell(row, col) {
  const v = value(row, col.key);
  if (v == null || v === "") return `<span class="tb-cell empty">—</span>`;
  const cls = `tb-cell${col.kind === "text" ? " t" : ""}`;
  if (col.kind === "pct") return `<span class="${cls}">${fmt(v * 100, col.dp)}%</span>`;
  if (col.kind === "num") return `<span class="${cls}">${fmt(v, col.dp)}</span>`;
  return `<span class="${cls}">${escapeHtml(String(v))}</span>`;
}

export function renderTable(list, pinned = new Set()) {
  const grid = COLS.map((c) => c.w).join(" ");

  // Pinned players ride above the filtered rows and are never filtered out — the point of a
  // pin is to keep someone in view while you narrow everything else around them.
  const pins = rows.filter((r) => pinned.has(r.rscId));
  const pinIds = new Set(pins.map((r) => r.rscId));
  const body = [...sorted(pins), ...sorted(list.filter((r) => !pinIds.has(r.rscId)))];

  const pools = heat ? heatPools(body) : {};

  const rowCells = (r, i) => {
    const stripe = i % 2 === 1 ? " odd" : "";
    const isPinned = pinIds.has(r.rscId);
    return COLS.map((c) => {
      const base = `tb-td${stripe}${isPinned ? " pinned" : ""}`;
      if (c.key === "pin") {
        return `<button class="${base} pin${isPinned ? " on" : ""}" data-pin="${r.rscId}"
                 title="${isPinned ? "Unpin" : "Pin to the top"}">${isPinned ? "★" : "☆"}</button>`;
      }
      if (c.key === "playerName") {
        return `<button class="${base} name" data-rsc="${r.rscId}" title="Open profile">
                  ${escapeHtml(r.playerName)}${r.onShortlist ? `<span class="tb-sl">SL</span>` : ""}
                </button>`;
      }
      if (r.isNew && c.group) {
        // One "NEW" spanning the season blocks reads better than nine dashes.
        return c.key === "latest1"
          ? `<div class="${base} t new">NEW</div>`
          : `<div class="${base}"></div>`;
      }
      return `<div class="${base}${c.group ? ` g-${c.group}` : ""}${c.align === "right" ? " r" : ""}"${heatStyle(r, c, pools)}>${cell(r, c)}</div>`;
    }).join("");
  };

  return `
    <div class="tb-wrap">
      <div class="tb-bar">
        <span class="tb-count">${body.length} rows${pins.length ? ` · ${pins.length} pinned` : ""}</span>

        <button class="tb-heat${heat ? " on" : ""}" id="tb-heat"
                title="Shade the number columns by value — red is lowest, green is highest, scaled across the rows on screen">
          <span class="tb-heat-swatch"></span>Colour scale
        </button>

        <input type="text" id="tb-find" class="tb-find" placeholder="find a player…"
               value="${escapeHtml(findText)}" autocomplete="off" spellcheck="false" />
        <span class="tb-hint">☆ pins · click a name for the profile · click a header to sort</span>
      </div>

      <div class="tb-scroll">
        <div class="tb-grid" style="grid-template-columns: ${grid}">
          ${COLS.map((c) => `
            <button class="tb-th${sortKey === c.key ? " on" : ""}" data-sort="${c.key}"
                    title="${c.label ? `Sort by ${escapeHtml(c.label)}` : "Pinned"}">
              ${escapeHtml(c.label)}${sortKey === c.key ? `<i>${sortDesc ? "▾" : "▴"}</i>` : ""}
            </button>`).join("")}
          ${body.map(rowCells).join("")}
        </div>
      </div>
    </div>`;
}

let findText = "";
export function tableFind() { return findText; }
export function setTableFind(v) { findText = v; }

/**
 * The bar sits OUTSIDE .tb-scroll, and a filter/pin refresh swaps only the scroll region —
 * so those nodes survive while wireTable runs again over them. Binding them unguarded stacks
 * a second listener on the same element each refresh: merely wasteful for the find box, but
 * fatal for a toggle, where two handlers flip the state twice and it appears to do nothing.
 */
const wired = new WeakSet();
function once(el, event, fn) {
  if (!el || wired.has(el)) return;
  wired.add(el);
  el.addEventListener(event, fn);
}

/** Wires sorting, the season picker and name clicks. Callers re-render on the callbacks. */
export function wireTable(host, { onSort, onPick, onPin, onFind }) {
  host.querySelectorAll(".tb-th").forEach((b) =>
    b.addEventListener("click", () => {
      const key = b.dataset.sort;
      if (sortKey === key) sortDesc = !sortDesc;
      else { sortKey = key; sortDesc = COLS.find((c) => c.key === key)?.kind !== "text"; }
      onSort();
    }));


  host.querySelectorAll(".tb-td.name").forEach((b) =>
    b.addEventListener("click", () => onPick(b.dataset.rsc)));

  host.querySelectorAll(".tb-td.pin").forEach((b) =>
    b.addEventListener("click", () => onPin(b.dataset.pin)));

  once(host.querySelector("#tb-find"), "input", (e) => {
    findText = e.target.value;
    onFind();
  });

  // Toggling has to repaint the bar as well as the grid, so it goes through the full
  // re-render rather than the scroll-only refresh — otherwise the button keeps its old state.
  once(host.querySelector("#tb-heat"), "click", () => {
    heat = !heat;
    onSort();
  });
}
