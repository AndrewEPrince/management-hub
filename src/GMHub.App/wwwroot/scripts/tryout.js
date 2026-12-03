import { call } from "./bridge.js";
import { fmt, escapeHtml } from "./roster.js";

/**
 * Tryout Hub — one screen, two halves.
 *
 * The RUNNER on top is what you keep open while the tryout is happening: the current round's
 * lobbies, and one place to type the series score. The ROSTER below is where you add people and
 * write scouting notes, and it is what feeds the runner — the rotations are dealt from whoever
 * is in that list, never typed in.
 *
 * App-local throughout. A tryout is the GM's own scouting log, so no sync ever touches it.
 */

let host = null;
let data = null;
let round = 1;
let searchResults = [];
let searching = false;

export async function loadTryoutView() {
  host = document.getElementById("tryout-content");
  if (!host) return;
  await load({ sessionId: data?.sessionId });
}

async function load({ sessionId } = {}) {
  try {
    data = await call("tryout.get", sessionId ? { sessionId } : {});
  } catch (err) {
    host.innerHTML = `<p class="hint error">could not load tryouts — ${escapeHtml(err.message)}</p>`;
    return;
  }
  if (!data.franchiseName) {
    host.innerHTML = `<p class="hint">Set your franchise in <strong>Settings</strong> first.</p>`;
    return;
  }
  round = clampRound(round);
  render();
}

function clampRound(n) {
  const max = rounds();
  if (max === 0) return 1;
  return Math.min(max, Math.max(1, n));
}

function rounds() {
  return (data?.rotations ?? []).reduce((m, r) => Math.max(m, r.rotationNumber), 0);
}

function seatName(seat) {
  return data.participants.find((p) => p.seat === seat)?.playerName ?? `seat ${seat}`;
}

function thisRound() {
  return (data.rotations ?? []).filter((r) => r.rotationNumber === round);
}

// ---- render ----

let renaming = false;

// What a player's card carries. The desktop app shows all of it; the browser version asks
// for less through setTryoutCard.
let cardStyle = { rounds: true, verdicts: ["priority", "offer", "dnd"], list: "shortlist" };

/** Changes what the player cards carry: the "Take at" rounds, which verdicts, and which list
 *  the add button files someone on ("shortlist" or "longlist"). */
export function setTryoutCard(style) {
  cardStyle = { ...cardStyle, ...style };
  if (host && data?.franchiseName) render();
}

function render() {
  const session = data.sessions.find((s) => s.sessionId === data.sessionId);
  host.innerHTML = `
    <div class="ty-wrap">
      ${tierList()}
      <div class="ty-main">
        ${session ? `${sessionBar(session)}${runner()}${roster()}` : empty()}
      </div>
    </div>`;
  wire();
  const box = host.querySelector("#ty-name");
  if (box) { box.focus(); box.select(); }
}

function empty() {
  return `<p class="hint">No tryout sessions yet — press <strong>+ New</strong> beside a tier to start one.</p>`;
}

/**
 * The left side: the franchise's tiers, each with its own tryout sessions and its own button
 * for starting another. A session belongs to the tier it was started under.
 */
function tierList() {
  const groups = data.tiers.map((t) => ({
    tierId: t.tierId, name: t.name, sessions: data.sessions.filter((s) => s.tierId === t.tierId),
  }));
  // Sessions from before tiers were here, or from a tier the franchise no longer plays in.
  const loose = data.sessions.filter((s) => !data.tiers.some((t) => t.tierId === s.tierId));
  if (loose.length || !groups.length) groups.push({ tierId: null, name: "No tier", sessions: loose });

  return `<aside class="ty-tiers">
    ${groups.map((g) => `
      <div class="ty-tier">
        <div class="ty-thead"><span>${escapeHtml(g.name)}</span>
          <button class="ty-newbtn" data-new="${g.tierId ?? ""}"
                  title="Start a new ${escapeHtml(g.name)} tryout session">+ New</button></div>
        ${g.sessions.length
          ? g.sessions.map((s) => `<button class="ty-sess${s.sessionId === data.sessionId ? " on" : ""}"
                data-session="${s.sessionId}" title="${escapeHtml(s.name)}">${escapeHtml(s.name)}</button>`).join("")
          : `<span class="ty-none">no sessions</span>`}
      </div>`).join("")}
  </aside>`;
}

/** The open session's name, which can be changed, and the way to delete it. */
function sessionBar(session) {
  return `<div class="ty-bar">
    ${renaming
      ? `<input type="text" id="ty-name" class="ty-namein" maxlength="80" value="${escapeHtml(session.name)}"
                autocomplete="off" spellcheck="false" aria-label="Session name" />
         <button class="pv-tab" id="ty-name-save">Save</button>
         <button class="pv-tab" id="ty-name-cancel">Cancel</button>`
      : `<h2 class="ty-title" id="ty-title" title="Double-click to rename">${escapeHtml(session.name)}</h2>
         ${session.tier ? `<span class="ty-tag">${escapeHtml(session.tier)}</span>` : ""}
         <button class="pv-tab" id="ty-rename">Rename</button>`}
    <span class="ty-sp"></span>
    <button class="pv-tab" id="ty-del">Delete session</button>
  </div>`;
}

/** Top half: the current round, one card per lobby. */
function runner() {
  const n = data.participants.length;
  const max = rounds();

  if (n < data.minPlayers) {
    return `<section class="ty-runner">
      <p class="hint quiet">Add ${data.minPlayers - n} more player${data.minPlayers - n === 1 ? "" : "s"}
      to deal a schedule — a tryout needs ${data.minPlayers} to field two teams of three.</p>
    </section>`;
  }

  const lobbies = thisRound();
  const benched = (data.bench?.[round] ?? []).map(seatName);

  return `
    <section class="ty-runner">
      <div class="ty-rhead">
        <h2>Round ${round}<span class="ty-of"> of ${max}</span></h2>
        ${lobbies.length > 1 ? `<span class="ty-tag">${lobbies.length} lobbies</span>` : ""}
        ${benched.length ? `<span class="ty-bench">sitting: ${escapeHtml(benched.join(", "))}</span>` : ""}
        <span class="ty-sp"></span>
        <button class="pv-tab" id="ty-prev" ${round <= 1 ? "disabled" : ""}>‹</button>
        <button class="pv-tab" id="ty-next" ${round >= max ? "disabled" : ""}>›</button>
      </div>

      <div class="ty-lobbies">
        ${lobbies.map(lobbyCard).join("")}
      </div>

      <div class="ty-dots">
        ${Array.from({ length: max }, (_, i) => i + 1).map((r) => {
          const done = data.rotations.some((x) => x.rotationNumber === r && x.played);
          return `<button class="ty-dot${done ? " done" : ""}${r === round ? " now" : ""}"
                    data-round="${r}" title="Round ${r}">${r}</button>`;
        }).join("")}
      </div>
    </section>`;
}

function lobbyCard(r) {
  const blue = r.blue.map(seatName);
  const orange = r.orange.map(seatName);
  return `
    <div class="ty-lobby">
      ${(data.rotations.filter((x) => x.rotationNumber === round).length > 1)
        ? `<div class="ty-lname">Lobby ${r.lobby}</div>` : ""}
      <div class="ty-vs">
        <div class="ty-side b">
          <span class="ty-slbl">Blue</span>
          ${blue.map((nm) => `<div class="ty-p">${escapeHtml(nm)}</div>`).join("")}
        </div>
        <div class="ty-score">
          <input type="number" min="0" class="ty-in" data-side="blue"
                 data-rotation="${r.rotationNumber}" data-lobby="${r.lobby}"
                 value="${r.blueWins ?? ""}" placeholder="–" />
          <span class="ty-colon">:</span>
          <input type="number" min="0" class="ty-in" data-side="orange"
                 data-rotation="${r.rotationNumber}" data-lobby="${r.lobby}"
                 value="${r.orangeWins ?? ""}" placeholder="–" />
          <div class="ty-cap">series</div>
        </div>
        <div class="ty-side o">
          <span class="ty-slbl">Orange</span>
          ${orange.map((nm) => `<div class="ty-p">${escapeHtml(nm)}</div>`).join("")}
        </div>
      </div>
    </div>`;
}

/**
 * The three calls a GM actually makes at a tryout. The earlier set had "Depth" and "Pass",
 * which were invented rather than drawn from how the league talks — Pass meant the same thing
 * as DND, and Depth meant nothing at all.
 *
 * Offer only applies to a free agent: you cannot offer to someone already under contract.
 * It stays visible but disabled for anyone else rather than hidden, so the reason a button is
 * unavailable is legible instead of the button simply not being there.
 */
const VERDICTS = [
  ["priority", "Priority", "Focus on this player"],
  ["offer", "Offer", "Extend an offer — free agents only"],
  ["dnd", "DND", "Do not draft"],
];

/** Contract statuses that can actually receive an offer. */
function isFreeAgent(p) {
  const s = (p.contractStatus ?? "").toLowerCase();
  return s.includes("free agent") || s.includes("perm fa") || s.includes("waiting");
}

/** Bottom half: who is here, what you think of them. This list feeds the runner. */
function roster() {
  // Seat order — the order they were added — and deliberately NOT by wins. Ranking the cards
  // makes them jump every time a score is entered, so you reach for someone's note box and it
  // moves out from under you mid-session. The record is on each card anyway.
  const people = [...data.participants].sort((a, b) => a.seat - b.seat);

  return `
    <section class="ty-roster">
      <div class="ty-rhead">
        <h2>Players<span class="ty-of"> ${data.participants.length}</span></h2>
        <span class="ty-hint">the runner deals its rotations from this list</span>
        <span class="ty-sp"></span>
        <div class="ty-add">
          <input type="text" id="ty-q" class="ty-qin" placeholder="add a player…"
                 autocomplete="off" spellcheck="false" />
          ${searchPanel()}
        </div>
      </div>

      ${people.length === 0
        ? `<p class="hint quiet">Nobody yet. Search above — a name that matches the pool brings its
           MMR and keeper round with it.</p>`
        : `<div class="ty-cards">${people.map(card).join("")}</div>`}
    </section>`;
}

function searchPanel() {
  if (!searching || !searchResults.length) return "";
  return `<div class="ty-results">
    ${searchResults.map((r) => `
      <button class="ty-result" data-rsc="${escapeHtml(r.rscId)}" data-name="${escapeHtml(r.playerName)}">
        <span class="nm">${escapeHtml(r.playerName)}</span>
        <span class="mm">${fmt(r.mmr, 0)}</span>
        <span class="tr">${escapeHtml(r.tier ?? "—")}</span>
        <span class="st">${escapeHtml(r.contractStatus ?? "")}</span>
      </button>`).join("")}
  </div>`;
}

/**
 * True when keeping them costs a dearer pick than you said you'd spend. Rounds count upward
 * from most expensive, so a keeper round LOWER than the target round is the bad case: you'd
 * part with a 4th, but holding them takes a 2nd. Only meaningful for a player matched to the
 * pool, since that is where the keeper round comes from.
 */
function overpay(p) {
  return p.targetRound != null && p.keeperRound != null && p.keeperRound < p.targetRound;
}

function playedLabel(played) {
  return played ? ` · ${played} rotation${played === 1 ? "" : "s"}` : "";
}

function card(p) {
  const linked = p.mmr != null || p.poolTier;
  return `
    <div class="ty-card">
      <div class="ty-ctop">
        <span class="ty-nm">${escapeHtml(p.playerName)}</span>
        ${linked ? `<span class="ty-mm">${fmt(p.mmr, 0)}</span>` : `<span class="ty-unl" title="No pool match — MMR and keeper round unknown">unlinked</span>`}
        <span class="ty-sp"></span>
        <span class="ty-w">${p.wins}<span class="ty-l">–${p.losses}</span></span>
        <button class="ty-x" data-remove="${p.seat}" title="Remove from the session">×</button>
      </div>
      <div class="ty-meta">
        ${linked ? `${escapeHtml(p.poolTier ?? "—")}${p.keeperRound ? ` · R${p.keeperRound} keeper` : ""}${
          p.contractStatus ? ` · ${escapeHtml(p.contractStatus)}` : ""}` : "not in the player pool"}
        <span class="ty-played">${playedLabel(p.played)}</span>
      </div>
      <div class="ty-rounds">
        ${cardStyle.rounds ? `
        <span class="ty-rlbl" title="The earliest round you'd spend on them">Take at</span>
        ${[1, 2, 3, 4, 5, 6].map((n) => `
          <button class="ty-r${p.targetRound === n ? " on" : ""}"
                  data-round="${n}" data-seat="${p.seat}"
                  title="Would spend a round ${n} pick">${n}</button>`).join("")}
        ${overpay(p) ? `<span class="ty-over" title="Keeping them costs a round ${p.keeperRound} pick, which is dearer than the round ${p.targetRound} you'd spend">costs R${p.keeperRound}</span>` : ""}
        <span class="ty-sp"></span>` : ""}
        ${cardStyle.list === "longlist"
          ? `<button class="ty-sl" data-longlist="${p.seat}"
                title="Add to the longlist in Player Scouting">+ longlist</button>`
          : `<button class="ty-sl" data-shortlist="${p.seat}"
                title="Add to the shortlist — lands in Not placed for you to rank">+ shortlist</button>`}
      </div>

      <div class="ty-verdicts">
        ${VERDICTS.filter(([k]) => cardStyle.verdicts.includes(k)).map(([k, label, hint]) => {
          // Never block a verdict that is already set, or one recorded before the player
          // signed becomes impossible to clear — the button would be lit and inert.
          const blocked = k === "offer" && p.rscId && !isFreeAgent(p) && p.verdict !== k;
          return `<button class="ty-v v-${k}${p.verdict === k ? " on" : ""}${blocked ? " off" : ""}"
                  data-verdict="${k}" data-seat="${p.seat}" ${blocked ? "disabled" : ""}
                  title="${blocked ? `${escapeHtml(p.contractStatus ?? "under contract")} — not a free agent` : hint}">${label}</button>`;
        }).join("")}
      </div>
      <textarea class="ty-note" data-seat="${p.seat}" rows="2"
                placeholder="notes…">${escapeHtml(p.note ?? "")}</textarea>
    </div>`;
}

// ---- wiring ----

function wire() {
  host.querySelectorAll(".ty-sess").forEach((b) =>
    b.addEventListener("click", () => {
      round = 1;
      renaming = false;
      load({ sessionId: Number(b.dataset.session) });
    }));

  // A new session is started under the tier whose button was pressed.
  host.querySelectorAll(".ty-newbtn").forEach((b) =>
    b.addEventListener("click", async () => {
      const res = await call("tryout.createSession", b.dataset.new ? { tierId: Number(b.dataset.new) } : {});
      round = 1;
      renaming = false;
      await load({ sessionId: res.sessionId });
    }));

  const startRename = () => { renaming = true; render(); };
  host.querySelector("#ty-rename")?.addEventListener("click", startRename);
  host.querySelector("#ty-title")?.addEventListener("dblclick", startRename);

  const nameBox = host.querySelector("#ty-name");
  const saveName = async () => {
    if (!renaming) return;
    renaming = false;
    const name = nameBox.value.trim();
    const was = data.sessions.find((s) => s.sessionId === data.sessionId)?.name;
    // An emptied box is a change of mind, not a session with no name.
    if (name && name !== was) {
      try { await call("tryout.renameSession", { sessionId: data.sessionId, name }); } catch { /* left as it was */ }
    }
    await load({ sessionId: data.sessionId });
  };
  nameBox?.addEventListener("keydown", (e) => {
    if (e.key === "Enter") saveName();
    else if (e.key === "Escape") { renaming = false; render(); }
  });
  host.querySelector("#ty-name-save")?.addEventListener("click", saveName);
  host.querySelector("#ty-name-cancel")?.addEventListener("click", () => { renaming = false; render(); });

  host.querySelector("#ty-del")?.addEventListener("click", async () => {
    renaming = false;
    await call("tryout.deleteSession", { sessionId: data.sessionId });
    data = null;
    round = 1;
    await load();
  });

  host.querySelector("#ty-prev")?.addEventListener("click", () => { round = clampRound(round - 1); render(); });
  host.querySelector("#ty-next")?.addEventListener("click", () => { round = clampRound(round + 1); render(); });

  host.querySelectorAll(".ty-dot").forEach((b) =>
    b.addEventListener("click", () => { round = Number(b.dataset.round); render(); }));

  // Scores save on blur rather than per keystroke: typing "10" would otherwise store a 1 first.
  host.querySelectorAll(".ty-in").forEach((el) =>
    el.addEventListener("change", async () => {
      const card = el.closest(".ty-vs");
      const get = (side) => {
        const v = card.querySelector(`.ty-in[data-side="${side}"]`).value.trim();
        return v === "" ? null : Number(v);
      };
      await call("tryout.setResult", {
        sessionId: data.sessionId,
        rotation: Number(el.dataset.rotation),
        lobby: Number(el.dataset.lobby),
        blue: get("blue"),
        orange: get("orange"),
      });
      // Deliberately NOT a full re-render. Typing the Blue score fires this, and rebuilding
      // the runner would destroy the Orange box on the way to it — you would type the second
      // number into an element that no longer exists.
      await refreshTallies();
    }));

  host.querySelectorAll("[data-remove]").forEach((b) =>
    b.addEventListener("click", async () => {
      await call("tryout.removePlayer", { sessionId: data.sessionId, seat: Number(b.dataset.remove) });
      await load({ sessionId: data.sessionId });
    }));

  host.querySelectorAll(".ty-r").forEach((b) =>
    b.addEventListener("click", async () => {
      const seat = Number(b.dataset.seat);
      const n = Number(b.dataset.round);
      const current = data.participants.find((p) => p.seat === seat)?.targetRound;
      // Pressing the round already set clears it, so "undecided" stays reachable.
      await call("tryout.setRound", {
        sessionId: data.sessionId, seat, ...(current === n ? {} : { round: n }),
      });
      await load({ sessionId: data.sessionId });
    }));

  host.querySelectorAll(".ty-sl").forEach((b) =>
    b.addEventListener("click", async () => {
      const res = await call("tryout.toShortlist", {
        sessionId: data.sessionId, seat: Number(b.dataset.shortlist),
      });
      // Says what happened rather than looking identical whether it worked or not: already
      // there, no tier to file them under, or added and waiting to be ranked.
      b.textContent = !res.ok ? (res.reason ?? "couldn't add")
        : res.added ? `added to ${res.tier}` : "already on it";
      b.classList.toggle("ok", res.ok && res.added);
      setTimeout(() => { b.textContent = "+ shortlist"; b.classList.remove("ok"); }, 2200);
    }));

  host.querySelectorAll("[data-longlist]").forEach((b) =>
    b.addEventListener("click", async () => {
      let res;
      try { res = await call("tryout.toLonglist", { sessionId: data.sessionId, seat: Number(b.dataset.longlist) }); }
      catch { res = { ok: false }; }
      b.textContent = !res.ok ? (res.reason ?? "couldn't add") : res.added ? "added to longlist" : "already on it";
      b.classList.toggle("ok", Boolean(res.ok && res.added));
      setTimeout(() => { b.textContent = "+ longlist"; b.classList.remove("ok"); }, 2200);
    }));

  host.querySelectorAll(".ty-v").forEach((b) =>
    b.addEventListener("click", async () => {
      const seat = Number(b.dataset.seat);
      const current = data.participants.find((p) => p.seat === seat)?.verdict;
      await call("tryout.setVerdict", {
        sessionId: data.sessionId, seat,
        verdict: current === b.dataset.verdict ? null : b.dataset.verdict,
      });
      await load({ sessionId: data.sessionId });
    }));

  host.querySelectorAll(".ty-note").forEach((el) =>
    el.addEventListener("change", () =>
      call("tryout.setNote", {
        sessionId: data.sessionId, seat: Number(el.dataset.seat), note: el.value,
      })));

  const q = host.querySelector("#ty-q");
  q?.addEventListener("input", async () => {
    const text = q.value.trim();
    if (text.length < 2) { searching = false; searchResults = []; repaintResults(); return; }
    const res = await call("tryout.search", { query: text });
    searching = true;
    searchResults = res.results ?? [];
    repaintResults();
  });

  // Enter adds whatever was typed, so a tryout guest who isn't in the pool still gets in.
  q?.addEventListener("keydown", async (e) => {
    if (e.key !== "Enter" || !q.value.trim()) return;
    await addPlayer(q.value.trim(), null);
  });

  host.querySelectorAll(".ty-result").forEach((b) =>
    b.addEventListener("click", () => addPlayer(b.dataset.name, b.dataset.rsc)));
}

/**
 * Re-reads the session and repaints only the derived parts — the win tallies and the round
 * dots. The score inputs and the note boxes keep their DOM, so whatever is half-typed in one
 * of them survives.
 */
async function refreshTallies() {
  try {
    data = await call("tryout.get", { sessionId: data.sessionId });
  } catch {
    return;
  }

  const cards = host.querySelector(".ty-cards");
  if (cards) {
    const people = data.participants;
    // Only the summary line changes; the textarea is left in place so a part-written note
    // is not thrown away by someone entering a score.
    people.forEach((p) => {
      const card = cards.querySelector(`.ty-note[data-seat="${p.seat}"]`)?.closest(".ty-card");
      const w = card?.querySelector(".ty-w");
      if (w) w.innerHTML = `${p.wins}<span class="ty-l">–${p.losses}</span>`;
      const played = card?.querySelector(".ty-played");
      if (played) played.textContent = playedLabel(p.played);
    });
  }

  host.querySelectorAll(".ty-dot").forEach((d) => {
    const r = Number(d.dataset.round);
    d.classList.toggle("done", data.rotations.some((x) => x.rotationNumber === r && x.played));
  });
}

async function addPlayer(name, rscId) {
  await call("tryout.addPlayer", {
    sessionId: data.sessionId, name, ...(rscId ? { rscId } : {}),
  });
  searching = false;
  searchResults = [];
  await load({ sessionId: data.sessionId });
}

/**
 * Only the dropdown repaints while typing. Re-rendering the section would replace the input
 * and lose the caret, which is how a search box ends up reversing what you type.
 */
function repaintResults() {
  const add = host.querySelector(".ty-add");
  if (!add) return;
  add.querySelector(".ty-results")?.remove();
  const staged = document.createElement("div");
  staged.innerHTML = searchPanel();
  const panel = staged.firstElementChild;
  if (!panel) return;
  add.appendChild(panel);
  panel.querySelectorAll(".ty-result").forEach((b) =>
    b.addEventListener("click", () => addPlayer(b.dataset.name, b.dataset.rsc)));
}
