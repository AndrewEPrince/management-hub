import { call } from "./bridge.js";
import { fmt, escapeHtml } from "./roster.js";

/**
 * The scouting card — everything the app knows about one player, in one overlay.
 *
 * It exists because the two halves of a keeper decision live in different places: what the
 * league recorded (playstyle, season history) and what YOU decided (tryout notes, the round
 * you'd spend, the verdict). Opening it from the Roster Planner puts both in front of you at
 * the moment the decision is actually being made.
 *
 * Composed, not duplicated — the radar and season table are the same data the Players tab
 * builds, so there is one definition of a percentile in the app.
 */

let el = null;

const VERDICT_LABEL = {
  priority: "Priority", offer: "Offer", depth: "Depth", pass: "Pass",
};

export async function openScouting(rscId) {
  mount();
  el.hidden = false;
  el.innerHTML = `<div class="sc-panel"><p class="hint">loading…</p></div>`;

  let res;
  try {
    res = await call("scouting.get", { rscId });
  } catch (err) {
    el.innerHTML = `<div class="sc-panel"><p class="hint error">${escapeHtml(err.message)}</p></div>`;
    return;
  }

  el.innerHTML = res.found ? render(res) : `<div class="sc-panel"><p class="hint">No record for this player.</p></div>`;
  el.querySelector(".sc-close")?.addEventListener("click", close);
}

function mount() {
  if (el) return;
  el = document.createElement("div");
  el.className = "sc-scrim";
  el.hidden = true;
  // Clicking the backdrop closes; clicking inside the panel must not.
  el.addEventListener("click", (e) => { if (e.target === el) close(); });
  document.addEventListener("keydown", (e) => { if (e.key === "Escape" && !el.hidden) close(); });
  document.body.appendChild(el);
}

function close() {
  if (el) el.hidden = true;
}

function render({ profile, tryouts }) {
  const p = profile;
  return `
    <div class="sc-panel" role="dialog" aria-label="Scouting card">
      <header class="sc-head">
        <h1>${escapeHtml(p.playerName)}</h1>
        <span class="sc-meta">${escapeHtml(p.tier ?? "—")}</span>
        <span class="sc-meta">${fmt(p.currentMmr)} MMR</span>
        ${p.keeperRound ? `<span class="sc-keep">R${p.keeperRound} keeper</span>` : ""}
        <span class="sc-meta">${escapeHtml(p.contractStatus ?? "—")}</span>
        ${p.franchiseName ? `<span class="sc-meta">${escapeHtml(p.franchiseName)}</span>` : ""}
        <span class="sc-sp"></span>
        <button class="sc-close" title="Close">✕</button>
      </header>

      ${scouting(tryouts, p)}

      <div class="sc-cols">
        <section class="sc-block">
          <h2>Playstyle${p.radarTier ? ` · against ${escapeHtml(p.radarTier)} peers · ${escapeHtml(p.radarSeason ?? "")}` : ""}</h2>
          ${bars(p.radar)}
          ${p.peerCount ? `<p class="sc-cap">${p.peerCount} peers with ${p.minGamesForPeers}+ games</p>` : ""}
        </section>

        <section class="sc-block">
          <h2>Typical output</h2>
          ${typical(p.typical)}
        </section>
      </div>

      <section class="sc-block">
        <h2>Season by season</h2>
        ${seasons(p.seasons)}
      </section>
    </div>`;
}

/** The franchise's own judgement. First, because it is the thing only this app holds. */
function scouting(tryouts, p) {
  if (!tryouts?.length) {
    return `<section class="sc-scout empty">
      <span class="sc-slbl">Scouting</span>
      <span class="sc-none">No tryout record — they have not been through one of your sessions.</span>
    </section>`;
  }

  return `
    <section class="sc-scout">
      <span class="sc-slbl">Scouting</span>
      ${tryouts.map((t) => `
        <div class="sc-try">
          <div class="sc-tline">
            <span class="sc-tname">${escapeHtml(t.sessionName)}</span>
            ${t.tier ? `<span class="sc-meta">${escapeHtml(t.tier)}</span>` : ""}
            ${t.targetRound
              ? `<span class="sc-round r${t.targetRound}">take at R${t.targetRound}</span>` : ""}
            ${t.verdict
              ? `<span class="sc-verdict v-${escapeHtml(t.verdict)}">${escapeHtml(VERDICT_LABEL[t.verdict] ?? t.verdict)}</span>` : ""}
            ${t.played
              ? `<span class="sc-meta">${t.wins}–${t.losses} · ${t.played} rotation${t.played === 1 ? "" : "s"}</span>` : ""}
            ${overpay(t, p) ? `<span class="sc-over">costs R${p.keeperRound}</span>` : ""}
          </div>
          ${t.note ? `<p class="sc-note">${escapeHtml(t.note)}</p>` : ""}
        </div>`).join("")}
    </section>`;
}

/** Keeping them costs a dearer pick than the round you said you'd spend. */
function overpay(t, p) {
  return t.targetRound != null && p.keeperRound != null && p.keeperRound < t.targetRound;
}

/**
 * Percentile bars rather than a radar. The overlay is narrower than the Players tab's pane,
 * and a shrunken radar loses the axis labels that make it readable at all.
 */
function bars(radar) {
  if (!radar?.length) return `<p class="sc-none">No stats to compare.</p>`;
  return `<div class="sc-bars">
    ${radar.map((a) => {
      if (a.percentile == null) {
        return `<div class="sc-bar none">
          <span class="k">${escapeHtml(a.label)}</span>
          <span class="track"></span>
          <span class="v">no data</span></div>`;
      }
      const band = a.percentile >= 67 ? "hi" : a.percentile >= 34 ? "mid" : "lo";
      return `<div class="sc-bar">
        <span class="k">${escapeHtml(a.label)}${a.lowerIsBetter ? `<i class="sc-flip">low = good</i>` : ""}</span>
        <span class="track"><span class="fill ${band}" style="width:${a.percentile}%"></span></span>
        <span class="v">${a.percentile}<i>th</i></span>
      </div>`;
    }).join("")}
  </div>`;
}

function typical(rows) {
  if (!rows?.length) return `<p class="sc-none">No season stats.</p>`;
  return `<div class="sc-typ">
    ${rows.map((t) => {
      // Same formatting the Players tab uses, so one figure never reads two ways in one app.
      const pct = t.key === "shooting_pct" || t.key === "win_pct";
      const value = t.value == null
        ? "—"
        : pct ? `${fmt(t.value * 100, 1)}%` : fmt(t.value, t.key === "score" ? 1 : 2);
      return `
        <div class="sc-trow${t.value == null ? " empty" : ""}">
          <span class="k">${escapeHtml(t.label)}${t.lowerIsBetter ? `<i class="sc-flip">low = good</i>` : ""}</span>
          <span class="v">${value}</span>
          <span class="b">${escapeHtml(t.basis ?? "")}</span>
        </div>`;
    }).join("")}
  </div>`;
}

function seasons(rows) {
  if (!rows?.length) return `<p class="sc-none">No season history.</p>`;
  return `
    <div class="sc-seasons">
      <div class="h">Season</div><div class="h">Tier</div><div class="h">Team</div>
      <div class="h r">GP</div><div class="h r">W–L</div><div class="h r">Win%</div>
      <div class="h r">Score</div><div class="h r">G</div><div class="h r">A</div><div class="h r">Sv</div>
      ${rows.map((s) => `
        <div>${escapeHtml(s.season ?? "")}</div>
        <div class="dim">${escapeHtml(s.tier ?? "—")}</div>
        <div class="dim ell">${escapeHtml(s.team ?? "—")}</div>
        <div class="r">${s.gamesPlayed ?? "—"}</div>
        <div class="r">${s.wins ?? 0}–${s.losses ?? 0}</div>
        <div class="r">${s.winPct == null ? "—" : `${fmt(s.winPct * 100, 1)}%`}</div>
        <div class="r">${fmt(s.scorePg, 1)}</div>
        <div class="r">${fmt(s.goalsPg, 2)}</div>
        <div class="r">${fmt(s.assistsPg, 2)}</div>
        <div class="r">${fmt(s.savesPg, 2)}</div>`).join("")}
    </div>`;
}
