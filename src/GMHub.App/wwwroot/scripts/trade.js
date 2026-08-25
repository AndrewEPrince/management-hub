import { call } from "./bridge.js";
import { fmt, escapeHtml } from "./roster.js";

const host = document.getElementById("trade-content");

// Selected pickIds per side. A pick ticked on your side is one you GIVE.
const chosen = { mine: new Set(), theirs: new Set() };
// Players in the trade. Which side gives them is settled by who holds them, so there's no
// per-side list here — one flat list, keyed by whoever owns them now.
let players = [];
let data = null;        // { sides, tiers }
let franchises = [];
let commonOnly = false;
let showFutures = false;
// The committee message, regenerated on every selection change. Kept here so a re-render
// paints the last known text immediately instead of blanking while the bridge answers.
let tradeTextValue = "";
let textRequest = 0;

export async function loadTradeView() {
  host.innerHTML = `<p class="hint">loading…</p>`;
  try {
    const list = await call("trade.franchises");
    franchises = list.names;
    data = await call("trade.sides", {});
  } catch (err) {
    host.innerHTML = `<p class="hint error">could not load the trade view — ${escapeHtml(err.message)}</p>`;
    return;
  }
  if (data.empty || !data.sides) {
    host.innerHTML = `<p class="hint">No pick data yet — run a sync from <strong>Settings</strong>.</p>`;
    return;
  }
  render();
}

async function switchPartner(partner) {
  chosen.mine.clear();
  chosen.theirs.clear();
  players = [];   // they belonged to the old partner
  data = await call("trade.sides", { partner });
  render();
}

/** Players are valued by hand, so an unpriced one contributes nothing. */
function playerValue(p) {
  const n = Number(p.value);
  return Number.isFinite(n) ? n : 0;
}

function playersSection() {
  const mine = sideOf("mine");

  const row = (p, i) => {
    const giving = p.franchiseName === mine.franchise;
    return `
      <div class="tp-row ${giving ? "out" : "in"}">
        <span class="tp-dir" title="${giving ? "You give" : "You get"}">${giving ? "OUT" : "IN"}</span>
        <span class="tp-name">${escapeHtml(p.playerName)}</span>
        <span class="tp-tier">${escapeHtml(p.tier ?? "—")}</span>
        <span class="tp-mmr">${fmt(p.currentMmr)}</span>
        <span class="tp-keep">${p.keeperRound ? `R${p.keeperRound} keeper` : ""}</span>
        <span class="tp-to">→ ${escapeHtml(p.destinationTeam ?? "no team in that tier")}</span>
        <label class="tp-val">
          value
          <input type="number" step="0.1" min="0" data-idx="${i}" value="${p.value ?? ""}"
                 placeholder="0" />
        </label>
        <button class="tp-del" data-idx="${i}" title="Remove from the trade">×</button>
      </div>`;
  };

  const noTeam = players.filter((p) => !p.destinationTeam);

  return `
    <section class="tc-players">
      <div class="tp-head">
        <h2>Players</h2>
        <span class="tp-hint">Values are yours to set — the league has no player formula.</span>
      </div>
      <div class="tp-search">
        <input type="text" id="tp-q" placeholder="Search either roster to add a player…" spellcheck="false" />
        <div class="tp-results" id="tp-results"></div>
      </div>
      ${players.length ? `<div class="tp-list">${players.map(row).join("")}</div>` : ""}
      ${noTeam.length ? `<p class="tp-warn">${noTeam.map((p) => escapeHtml(p.playerName)).join(", ")}
         ${noTeam.length > 1 ? "have" : "has"} no team to go to — the receiving franchise doesn't field one in that tier.
         The message will say so rather than invent a team.</p>` : ""}
    </section>`;
}

function sideOf(key) {
  const s = data.sides;
  return key === "mine"
    ? { franchise: s.franchiseA, gm: s.gmA, picks: s.picksA }
    : { franchise: s.franchiseB, gm: s.gmB, picks: s.picksB };
}

/**
 * Chip state, in priority order:
 *   selected + keeper  -> red    (you're trading away a keeper)
 *   selected           -> blue
 *   free + needed      -> yellow (free for you, and the other side needs that round)
 *   keeper             -> locked (dim, 🔒)
 *   free               -> plain
 */
function chip(key, p) {
  const on = chosen[key].has(p.pickId);
  const keeper = !p.isFree;
  let cls = "tc";
  if (on && keeper) cls += " sel-keeper";
  else if (on) cls += " sel";
  else if (p.neededByOtherSide) cls += " needed";
  else if (keeper) cls += " locked";
  // The league's own curve only defines rounds 1-6, and futures only 1-5. Anything past
  // that scores nothing, so say so rather than quietly adding a 0 to the totals.
  const unvalued = p.value === 0;
  if (unvalued) cls += " unvalued";

  // A future you already owned, versus one you traded for.
  const acquired = p.isFuture && p.originFranchise && p.originFranchise !== sideOf(key).franchise;

  const what = p.isFuture
    ? `${p.tier} round ${p.round} future — ${acquired ? `${p.originGm}'s, acquired` : "your own"}`
    : `${p.tier} round ${p.round}, pick ${p.overallNumber}`;
  const why = keeper
    ? `Keeps ${p.keeperNote} — trading it gives up that keeper.`
    : p.neededByOtherSide
      ? "Free for you, and the other side is short a pick for a keeper in this round — charge a premium."
      : "Free to trade.";
  const title = `${what}\n${why}\n${unvalued
    ? "The league's value curve doesn't reach this round — it counts as 0."
    : `Value ${fmt(p.value, 1)}`}`;

  // Current picks are identified by their overall number. Futures have no slot yet, so an
  // ACQUIRED one is named after the GM it came from — but naming your own futures after
  // yourself just repeats the same name five times per tier and buries the acquired ones.
  const tag = p.isFuture
    ? (acquired ? `<span class="s fut">${escapeHtml(p.originGm ?? "acquired")}</span>` : "")
    : `<span class="s">${p.overallNumber ?? "—"}</span>`;

  return `
    <button class="${cls}" data-side="${key}" data-pick="${p.pickId}" title="${escapeHtml(title)}">R${p.round}${tag}</button>`;
}

function band(tier) {
  const inTier = (key, future) =>
    sideOf(key).picks.filter((p) => p.tierId === tier.tierId && !!p.isFuture === future);

  const mine = inTier("mine", false);
  const theirs = inTier("theirs", false);
  // Next season's picks, as they stand: everything this franchise now owns for that season,
  // which already includes futures traded in and excludes futures traded away.
  const mineF = showFutures ? inTier("mine", true) : [];
  const theirsF = showFutures ? inTier("theirs", true) : [];

  const held = (cur, fut) => cur.length + fut.length;
  if (held(mine, mineF) + held(theirs, theirsF) === 0) return "";
  // "Common tiers only" hides bands where just one side holds anything.
  if (commonOnly && (held(mine, mineF) === 0 || held(theirs, theirsF) === 0)) return "";

  // Futures sit on their own indented line under the current picks rather than trailing
  // them, so a long current-pick row can't push them out of sight.
  const cell = (cur, fut, key) => `
    <div class="tc-cell">
      <div class="tc-now">${cur.length ? cur.map((p) => chip(key, p)).join("") : `<span class="tc-none">none</span>`}</div>
      ${fut.length ? `
        <div class="tc-fut">
          <span class="tc-futlabel">futures</span>
          ${fut.map((p) => chip(key, p)).join("")}
        </div>` : ""}
    </div>`;

  const freeCount = (list) => list.filter((p) => p.isFree).length;

  return `
    <div class="tc-band">
      <div class="tc-tier">
        ${escapeHtml(tier.name)}
        <small>${freeCount(mine)} / ${freeCount(theirs)} free</small>
      </div>
      ${cell(mine, mineF, "mine")}
      ${cell(theirs, theirsF, "theirs")}
    </div>`;
}

function render() {
  const mine = sideOf("mine");
  const theirs = sideOf("theirs");
  const give = mine.picks.filter((p) => chosen.mine.has(p.pickId));
  const get = theirs.picks.filter((p) => chosen.theirs.has(p.pickId));

  // Players count toward the balance at whatever you priced them at.
  const playersOut = players.filter((p) => p.franchiseName === mine.franchise);
  const playersIn = players.filter((p) => p.franchiseName !== mine.franchise);

  const giveVal = give.reduce((s, p) => s + p.value, 0) + playersOut.reduce((s, p) => s + playerValue(p), 0);
  const getVal = get.reduce((s, p) => s + p.value, 0) + playersIn.reduce((s, p) => s + playerValue(p), 0);
  const delta = getVal - giveVal;
  const state = Math.abs(delta) < 0.05 ? "even" : delta > 0 ? "gain" : "loss";

  const keepersOut = give.filter((p) => !p.isFree);
  const keepersIn = get.filter((p) => !p.isFree);

  // The league's curve stops at round 6, so anything later adds nothing to the totals.
  // Say that out loud rather than leaving it to a tooltip.
  const unvalued = [...mine.picks, ...theirs.picks]
    .filter((p) => (showFutures || !p.isFuture) && p.value === 0).length;

  host.innerHTML = `
    <header class="tc-bar">
      <h1>Trade</h1>
      <div class="tc-vs">
        <span class="tc-me">${escapeHtml(mine.franchise)}</span>
        <span class="tc-arrows">⇄</span>
        <select id="tc-partner">
          ${franchises.filter((f) => f !== mine.franchise).map((f) =>
            `<option value="${escapeHtml(f)}"${f === theirs.franchise ? " selected" : ""}>${escapeHtml(f)}</option>`).join("")}
        </select>
      </div>
      <span class="tc-sp"></span>
      <div class="tc-bal ${state}">
        <span class="n">${delta > 0 ? "+" : ""}${fmt(delta, 1)}</span>
        <span class="l">${state === "even" ? "even" : delta > 0 ? "to you" : "against you"}</span>
      </div>
    </header>

    <div class="tc-legend">
      <span><i class="k-needed"></i> free &amp; the other side is short a keeper pick here</span>
      <span><i class="k-sel"></i> in the trade</span>
      <span><i class="k-keeper"></i> keeper pick in the trade</span>
      <span><i class="k-locked"></i> keeper attached</span>
      <label class="tc-toggle"><input type="checkbox" id="tc-futures" ${showFutures ? "checked" : ""} /> Show futures (${data.nextSeason})</label>
      <label class="tc-toggle"><input type="checkbox" id="tc-common" ${commonOnly ? "checked" : ""} /> Common tiers only</label>
    </div>
    ${unvalued ? `<p class="tc-note">${unvalued} pick${unvalued > 1 ? "s" : ""} land past where the league's value curve ends (round 6 for current picks, round 5 for futures) — still tradeable, but they count as 0 in the totals.</p>` : ""}

    ${keepersOut.length || keepersIn.length ? `
      <div class="tc-warn">
        <span class="ico">❗</span>
        <span>${[
          keepersOut.length ? `You're sending <b>${keepersOut.length} keeper pick${keepersOut.length > 1 ? "s" : ""}</b> — ${keepersOut.map((p) => escapeHtml(p.keeperNote)).join(", ")}. You lose ${keepersOut.length > 1 ? "them" : "him"} unless you replace the pick${keepersOut.length > 1 ? "s" : ""}.` : "",
          keepersIn.length ? `Incoming picks carry <b>${theirs.franchise}</b>'s keepers (${keepersIn.map((p) => escapeHtml(p.keeperNote)).join(", ")}) — they lose those.` : ""
        ].filter(Boolean).join(" ")}</span>
      </div>` : ""}

    <div class="tc-head">
      <div>tier <small>free: you / them</small></div>
      <div class="me">${escapeHtml(mine.franchise)} gives <b>${fmt(giveVal, 1)}</b></div>
      <div>${escapeHtml(theirs.franchise)} gives <b>${fmt(getVal, 1)}</b></div>
    </div>
    <div class="tc-bands">${data.tiers.map(band).join("")}</div>

    ${playersSection()}

    <section class="tc-out">
      <h2>Committee message</h2>
      <button id="tc-clear" ${give.length + get.length + players.length ? "" : "disabled"}>Clear trade</button>
      <button id="tc-copy" ${tradeTextValue ? "" : "disabled"}>Copy</button>
      <textarea id="tc-text" rows="12" readonly
        placeholder="Pick from both sides — the message writes itself as you go.">${escapeHtml(tradeTextValue)}</textarea>
    </section>`;

  wire();
  refreshText(give, get);
}

/** The trade text wants each player listed under the side RECEIVING them. */
function playersReceivedBy(franchise) {
  return players
    .filter((p) => p.franchiseName !== franchise)
    .map((p) => ({
      playerName: p.playerName,
      // Null when the member registry doesn't list them — the message then falls back to a
      // plain name rather than emitting an empty mention.
      discordId: p.discordId ?? null,
      destinationTeam: p.destinationTeam ?? ""
    }));
}

/**
 * Rebuilds the committee message for the current selection. Fired on every change rather
 * than behind a button, so a stale reply arriving late must not overwrite a newer one.
 */
async function refreshText(give, get) {
  const token = ++textRequest;
  const out = host.querySelector("#tc-text");
  const copy = host.querySelector("#tc-copy");

  if (give.length + get.length + players.length === 0) {
    tradeTextValue = "";
    out.value = "";
    copy.disabled = true;
    return;
  }

  const mine = sideOf("mine");
  const theirs = sideOf("theirs");
  const toItems = (picks, giverGm) => ({
    picks: picks.filter((p) => !p.isFuture).map((p) => ({
      tierId: p.tierId, round: p.round, overallNumber: p.overallNumber ?? 0
    })),
    futures: picks.filter((p) => p.isFuture).map((p) => ({
      // A future is named by the GM it originally belonged to, which is only the
      // current holder when the pick has never been traded.
      originatingGm: p.originGm ?? giverGm, season: data.nextSeason,
      tierId: p.tierId, round: p.round
    }))
  });

  try {
    // Whatever you give, they receive — so the sides swap in the message.
    const { text } = await call("trade.text", {
      sideA: {
        receivingGm: mine.gm || mine.franchise,
        ...toItems(get, theirs.gm || theirs.franchise),
        players: playersReceivedBy(mine.franchise)
      },
      sideB: {
        receivingGm: theirs.gm || theirs.franchise,
        ...toItems(give, mine.gm || mine.franchise),
        players: playersReceivedBy(theirs.franchise)
      }
    });
    if (token !== textRequest) return;
    tradeTextValue = text;
    out.value = text;
    copy.disabled = !text;
  } catch (err) {
    if (token !== textRequest) return;
    out.value = `could not build the message — ${err.message}`;
    copy.disabled = true;
  }
}

function wirePlayers() {
  const box = host.querySelector("#tp-q");
  const results = host.querySelector("#tp-results");
  let timer = null;

  const close = () => { results.classList.remove("open"); results.innerHTML = ""; };

  box.addEventListener("input", () => {
    clearTimeout(timer);
    const query = box.value.trim();
    if (query.length < 2) return close();

    // Debounced so a fast typist doesn't fire a query per keystroke.
    timer = setTimeout(async () => {
      const { results: hits } = await call("trade.players", { query, partner: sideOf("theirs").franchise });
      const already = new Set(players.map((p) => p.rscId ?? p.playerName));
      const fresh = hits.filter((h) => !already.has(h.rscId ?? h.playerName));

      if (fresh.length === 0) {
        results.innerHTML = `<p class="tp-none">${hits.length ? "already in the trade" : "no match on either roster"}</p>`;
      } else {
        results.innerHTML = fresh.map((h, i) => `
          <button class="tp-hit" data-hit="${i}">
            <span class="tp-name">${escapeHtml(h.playerName)}</span>
            <span class="tp-tier">${escapeHtml(h.tier ?? "—")}</span>
            <span class="tp-mmr">${fmt(h.currentMmr)}</span>
            <span class="tp-keep">${h.keeperRound ? `R${h.keeperRound}` : ""}</span>
            <span class="tp-from">${escapeHtml(h.franchiseName ?? "")}</span>
          </button>`).join("");

        results.querySelectorAll(".tp-hit").forEach((btn) => {
          btn.addEventListener("click", () => {
            players.push({ ...fresh[Number(btn.dataset.hit)], value: "" });
            box.value = "";
            close();
            render();
          });
        });
      }
      results.classList.add("open");
    }, 180);
  });

  box.addEventListener("blur", () => setTimeout(close, 150));

  host.querySelectorAll(".tp-del").forEach((btn) => {
    btn.addEventListener("click", () => {
      players.splice(Number(btn.dataset.idx), 1);
      render();
    });
  });

  host.querySelectorAll(".tp-val input").forEach((input) => {
    // Re-rendering on every keystroke would steal focus, so only the totals refresh
    // as you type; the row itself is already correct.
    input.addEventListener("input", () => {
      players[Number(input.dataset.idx)].value = input.value;
      refreshTotals();
    });
  });
}

/**
 * Updates the balance and the message without a full re-render, so typing in a player's
 * value box doesn't lose the cursor.
 */
function refreshTotals() {
  const mine = sideOf("mine");
  const theirs = sideOf("theirs");
  const give = mine.picks.filter((p) => chosen.mine.has(p.pickId));
  const get = theirs.picks.filter((p) => chosen.theirs.has(p.pickId));

  const out = players.filter((p) => p.franchiseName === mine.franchise);
  const inb = players.filter((p) => p.franchiseName !== mine.franchise);
  const giveVal = give.reduce((s, p) => s + p.value, 0) + out.reduce((s, p) => s + playerValue(p), 0);
  const getVal = get.reduce((s, p) => s + p.value, 0) + inb.reduce((s, p) => s + playerValue(p), 0);
  const delta = getVal - giveVal;
  const state = Math.abs(delta) < 0.05 ? "even" : delta > 0 ? "gain" : "loss";

  const bal = host.querySelector(".tc-bal");
  bal.className = `tc-bal ${state}`;
  bal.querySelector(".n").textContent = `${delta > 0 ? "+" : ""}${fmt(delta, 1)}`;
  bal.querySelector(".l").textContent = state === "even" ? "even" : delta > 0 ? "to you" : "against you";

  const heads = host.querySelectorAll(".tc-head b");
  if (heads.length === 2) {
    heads[0].textContent = fmt(giveVal, 1);
    heads[1].textContent = fmt(getVal, 1);
  }
  refreshText(give, get);
}

function wire() {
  host.querySelector("#tc-partner").addEventListener("change", (e) => switchPartner(e.target.value));

  host.querySelector("#tc-common").addEventListener("change", (e) => {
    commonOnly = e.target.checked;
    render();
  });

  host.querySelector("#tc-futures").addEventListener("change", (e) => {
    showFutures = e.target.checked;
    // Hiding futures also drops any from the trade — otherwise they'd keep moving the
    // balance from off-screen.
    if (!showFutures) {
      for (const key of ["mine", "theirs"]) {
        for (const p of sideOf(key).picks) if (p.isFuture) chosen[key].delete(p.pickId);
      }
    }
    render();
  });

  host.querySelectorAll(".tc[data-pick]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const set = chosen[btn.dataset.side];
      const id = Number(btn.dataset.pick);
      if (set.has(id)) set.delete(id); else set.add(id);
      render();
    });
  });

  host.querySelector("#tc-clear")?.addEventListener("click", () => {
    chosen.mine.clear();
    chosen.theirs.clear();
    players = [];
    render();
  });

  wirePlayers();

  host.querySelector("#tc-copy")?.addEventListener("click", async () => {

    const out = host.querySelector("#tc-text");
    await navigator.clipboard.writeText(out.value).catch(() => { out.select(); document.execCommand("copy"); });
    const btn = host.querySelector("#tc-copy");
    btn.textContent = "Copied";
    setTimeout(() => { btn.textContent = "Copy"; }, 1400);
  });
}
