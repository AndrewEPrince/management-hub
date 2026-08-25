import { call } from "./bridge.js";
import { fmt, escapeHtml } from "./roster.js";
import { fillInvite, copyText, unfilledTags } from "./invitetext.js";
import { onPoll, pollNow, toggleWatch, watchState } from "./draftwatch.js";

/**
 * Draft board — your shortlist for one tier, live.
 *
 * Three states, read straight off who currently owns each player: still on the board, gone to
 * someone else (struck through), or drafted by us (green). The point is to be able to glance
 * at your own list mid-draft and see what is left without cross-referencing anything.
 *
 * Kept live by polling the Contracts tab, which is the sheet the league updates as picks are
 * made. Polling is opt-in and stops when you leave: a ten-second network call running all week
 * because a tab was left open is not a background task anyone asked for.
 */

let host = null;
let data = null;
let tierId = null;
let unsubscribe = null;

export async function loadDraftView() {
  host = document.getElementById("draft-content");
  if (!host) return;

  // Re-render on every poll. Subscribing once per mount rather than once per module keeps a
  // stale closure from a previous visit out of the way.
  unsubscribe?.();
  unsubscribe = onPoll(() => load());

  await load();
}

async function load() {
  try {
    data = await call("draft.board", tierId ? { tierId } : {});
  } catch (err) {
    host.innerHTML = `<p class="hint error">could not load — ${escapeHtml(err.message)}</p>`;
    return;
  }
  if (!data.franchiseName) {
    host.innerHTML = `<p class="hint">Set your franchise in <strong>Settings</strong> first.</p>`;
    return;
  }
  tierId = data.tierId;
  render();
}

function render() {
  const rows = data.rows ?? [];
  const rest = data.rest ?? [];
  const offList = data.oursOffList ?? [];
  const ours = rows.filter((r) => r.state === "ours").length;
  const taken = rows.filter((r) => r.state === "taken").length;
  const open = rows.filter((r) => r.state === "open").length;

  host.innerHTML = `
    <div class="df-bar">
      <select id="df-tier" class="sn-select">
        ${(data.tiers ?? []).map((t) => `
          <option value="${t.tierId}" ${t.tierId === tierId ? "selected" : ""}>${escapeHtml(t.name)}</option>`).join("")}
      </select>
      <span class="df-counts">
        <span class="df-c open">${open} still on the board</span>
        <span class="df-c ours">${ours} ours</span>
        <span class="df-c taken">${taken} gone</span>
      </span>
      <span class="df-sp"></span>
      <span class="df-pool">${data.poolLeft} draft eligible league-wide</span>
      <button class="pv-tab${watchState().watching ? " on" : ""}" id="df-watch">
        ${watchState().watching ? "● Watching" : "Watch draft"}
      </button>
      <button class="pv-tab" id="df-now">Refresh</button>
    </div>
    <p class="df-status">${status()}</p>

    ${rows.length === 0
      ? `<p class="hint quiet">Nothing on this tier's shortlist yet — add candidates in the Roster Planner.</p>`
      : `<div class="df-list">${rows.map(row).join("")}</div>`}

    ${offList.length === 0 ? "" : `
      <h3 class="df-h">Also ours<span class="df-hn">drafted in this tier but never on the shortlist</span></h3>
      <div class="df-list">${offList.map(oursRow).join("")}</div>`}

    ${rest.length === 0 ? "" : `
      <h3 class="df-h">Still available<span class="df-hn">everyone else undrafted in this tier, best MMR first</span></h3>
      <div class="df-list rest">${rest.map(restRow).join("")}</div>`}`;
  wire();
}

function status() {
  const w = watchState();
  if (w.error) return `<span class="err">${escapeHtml(w.error)}</span>`;
  if (!w.watching)
    return `Not watching. Press <strong>Watch draft</strong> to check the Contracts sheet every ${w.intervalSeconds} seconds — it refreshes the Invites tab too.`;
  return w.lastPoll ? `Checked ${w.lastPoll}. Invites are updating too.` : "Checking…";
}

/**
 * The pick, then the Invite button. Only for players we actually took — there is nothing to
 * welcome someone to until they are ours.
 */
function pickCell(r) {
  const at = r.round ? `R${r.round}${r.pick ? `·${r.pick}` : ""}` : "";
  if (r.state !== "ours") return `<span class="df-pick"></span><span class="df-inv"></span>`;

  return `
    <span class="df-pick">${at}</span>
    <span class="df-inv">
      <button class="df-invite${r.invited ? " done" : ""}" data-invite="${escapeHtml(r.rscId ?? "")}"
              ${r.discordId ? "" : "disabled"}
              title="${r.discordId
                ? "Copy the welcome message, then open their Discord to paste it"
                : "No Discord ID in the member registry"}">
        ${r.invited ? "invited ✓" : "Invite"}
      </button>
    </span>`;
}

function row(r) {
  const where = r.state === "ours" ? (r.teamName ?? "ours")
    : r.state === "taken" ? r.franchise
    : (r.status ?? "available");

  return `
    <div class="df-row ${r.state}${r.placed ? "" : " unplaced"}">
      <span class="df-rank">${r.placed ? r.rank : "–"}</span>
      <span class="df-name">${escapeHtml(r.name)}</span>
      <span class="df-mmr">${fmt(r.mmr, 0)}</span>
      <span class="df-kpr">${r.keeperRound ? `R${r.keeperRound}` : ""}</span>
      <span class="df-where">${escapeHtml(where ?? "")}</span>
      ${pickCell(r)}
      <span class="df-note">${escapeHtml(r.notes ?? "")}</span>
    </div>`;
}

/** Ours, but never shortlisted. Shows the pick where the draft board supplied one. */
function oursRow(r) {
  return `
    <div class="df-row ours">
      <span class="df-rank"></span>
      <span class="df-name">${escapeHtml(r.name)}</span>
      <span class="df-mmr">${fmt(r.mmr, 0)}</span>
      <span class="df-kpr">${r.keeperRound ? `R${r.keeperRound}` : ""}</span>
      <span class="df-where">${escapeHtml(r.teamName ?? "ours")}</span>
      ${pickCell({ ...r, state: "ours" })}
      <span class="df-note"></span>
    </div>`;
}

/** Not on the shortlist, so no rank and no state — just who is left and how good they are. */
function restRow(r) {
  return `
    <div class="df-row open">
      <span class="df-rank"></span>
      <span class="df-name">${escapeHtml(r.name)}</span>
      <span class="df-mmr">${fmt(r.mmr, 0)}</span>
      <span class="df-kpr">${r.keeperRound ? `R${r.keeperRound}` : ""}</span>
      <span class="df-where">${escapeHtml(r.status ?? "")}</span>
      <span class="df-pick"></span><span class="df-inv"></span>
      <span class="df-note"></span>
    </div>`;
}

function wire() {
  host.querySelector("#df-tier")?.addEventListener("change", (e) => {
    tierId = Number(e.target.value);
    load();
  });

  host.querySelector("#df-watch")?.addEventListener("click", () => { toggleWatch(); render(); });
  host.querySelector("#df-now")?.addEventListener("click", () => pollNow());

  host.querySelectorAll(".df-invite").forEach((b) =>
    b.addEventListener("click", () => invite(b)));
}

/**
 * Copy the welcome message, open their Discord so it can be pasted, and record that they were
 * invited — the same three things you would otherwise do across two screens.
 *
 * The tick is only set once the copy actually SUCCEEDED. Marking someone invited when the
 * clipboard silently failed leaves a player nobody ever messaged, showing as handled.
 */
async function invite(button) {
  const rscId = button.dataset.invite;
  const all = [...(data.rows ?? []), ...(data.oursOffList ?? [])];
  const p = all.find((r) => r.rscId === rscId);
  if (!p) return;

  const message = fillInvite(data.invite?.template, {
    player: p.name,
    franchise: data.invite?.franchise,
    prefix: data.invite?.prefix,
    gm: data.invite?.gm,
    tier: p.tierName,
    team: p.teamName,
    discordInvite: data.invite?.discordInvite,
  });

  // Refuse rather than paste a half-built message at a new signing. The usual cause is a pick
  // that has landed in Contracts before the app knows which tier and team they joined — one
  // poll later it fills in, so the fix is to wait, not to send it anyway.
  const missing = unfilledTags(message);
  if (missing.length) {
    button.textContent = `missing ${missing[0]}`;
    button.title = `Not copied — ${missing.join(", ")} could not be filled yet. `
      + `Press Refresh, or set the missing details under Invites → Message & settings.`;
    setTimeout(() => { button.textContent = p.invited ? "invited ✓" : "Invite"; }, 3000);
    return;
  }

  const copied = await copyText(message);
  if (!copied) {
    button.textContent = "copy failed";
    setTimeout(() => { button.textContent = p.invited ? "invited ✓" : "Invite"; }, 2000);
    return;
  }

  await call("invites.setFlag", { rscId, flag: "invited", value: true }).catch(() => {});
  p.invited = true;
  button.classList.add("done");
  button.textContent = "copied — paste it";

  if (p.discordId) await call("shell.openDiscordUser", { discordId: p.discordId }).catch(() => {});

  setTimeout(() => { button.textContent = "invited ✓"; }, 2500);
}

