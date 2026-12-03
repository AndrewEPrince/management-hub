import { call } from "./bridge.js";
import { escapeHtml } from "./roster.js";
import { copyText } from "./invitetext.js";

const host = document.getElementById("board-content");

// Lanes are read left to right as intent, which is how a board is actually used: "what am I
// shopping for" rather than "what does Master look like".
const LANES = [
  { key: "trade_up", label: "Trade Up" },
  { key: "trade_down", label: "Trade Down" },
  { key: "trade_for", label: "Trade For" },
  { key: "trade_away", label: "Trade Away" },
  { key: "players", label: "Players" },
];

let data = null;
let options = null;     // your picks and players, for the add picker
let adding = null;      // which lane's picker is open
let editing = null;     // entryId whose overlay is open
let showFutures = false;

function ordinal(n) {
  const teen = n % 100;
  if (teen >= 11 && teen <= 13) return `${n}th`;
  return `${n}${["th", "st", "nd", "rd"][n % 10] ?? "th"}`.replace(/(\d)(?:th)(?=st|nd|rd)/, "$1");
}

/** How the league writes a pick on the board: "1st Round (16)". */
function pickText(p) {
  return p.isFuture
    ? `${ordinal(p.round)} Round ${options.nextSeason} future`
    : `${ordinal(p.round)} Round (${p.overallNumber})`;
}

/** And a player: "Jolt (1st - 1645)". */
function playerText(pl) {
  const mmr = pl.mmr == null ? "" : Math.round(pl.mmr);
  if (pl.keeperRound && mmr) return `${pl.playerName} (${ordinal(pl.keeperRound)} - ${mmr})`;
  if (mmr) return `${pl.playerName} (${mmr})`;
  return pl.playerName;
}

export async function loadBoardView() {
  host.innerHTML = `<p class="hint">loading…</p>`;
  try {
    data = await call("board.get");
  } catch (err) {
    host.innerHTML = `<p class="hint error">could not load the board — ${escapeHtml(err.message)}</p>`;
    return;
  }
  if (!data.franchiseName) {
    host.innerHTML = `<p class="hint">No franchise selected — pick yours in <strong>Settings</strong> first.</p>`;
    return;
  }
  render();
}

/** First line of the note, shortened — enough to recognise, not enough to crowd the card. */
function notePreview(note) {
  if (!note) return "";
  const firstLine = note.split("\n").find((l) => l.trim().length > 0) ?? "";
  const trimmed = firstLine.trim();
  return trimmed.length > 64 ? `${trimmed.slice(0, 63)}…` : trimmed;
}

function card(entry) {
  const preview = notePreview(entry.note);
  return `
    <button class="bd-card lane-${entry.category}" data-entry="${entry.entryId}">
      <span class="bd-tier">${escapeHtml(entry.tier)}</span>
      <span class="bd-text">${escapeHtml(entry.text)}</span>
      ${preview
        ? `<span class="bd-note">${escapeHtml(preview)}</span>`
        : `<span class="bd-note empty">+ note</span>`}
    </button>`;
}

function lane(l) {
  const entries = data.entries.filter((e) => e.category === l.key);
  const isAdding = adding === l.key;

  return `
    <section class="bd-lane lane-${l.key}">
      <header class="bd-lanehead">
        <span class="bd-lanename">${l.label}</span>
        <span class="bd-count">${entries.length || ""}</span>
      </header>
      <div class="bd-cards">
        ${entries.map(card).join("")}
        <button class="bd-add${isAdding ? " open" : ""}" data-lane="${l.key}">+ add</button>
      </div>
    </section>`;
}

/**
 * The add picker. Shows your actual inventory in the Trade tab's tier-band shape rather
 * than asking you to type a pick out — you already own these, so typing them again is both
 * slower and a chance to get the number wrong.
 *
 * The Players lane picks from your roster instead; and a free-text box stays, because plenty
 * of real board entries aren't one pick ("2x 4th -> 3rd", or a round you want but don't own).
 */
function picker() {
  if (adding === null) return "";
  const lane = LANES.find((l) => l.key === adding);
  if (!options) return `<div class="bd-scrim"><div class="bd-dialog bd-wide"><p class="hint">loading your picks…</p></div></div>`;

  const isPlayers = adding === "players";
  const taken = new Set(
    data.entries.filter((e) => e.category === adding).map((e) => `${e.tierId}:${e.round}:${e.overallNumber}`));

  let body;
  if (isPlayers) {
    const byTier = groupBy(options.players, (p) => p.tier);
    body = Object.entries(byTier).map(([tier, list]) => `
      <div class="bd-band">
        <div class="bd-bandtier">${escapeHtml(tier)}</div>
        <div class="bd-bandpicks">
          ${list.map((pl) => `
            <button class="bd-chip player" data-player="${escapeHtml(playerText(pl))}" data-tier="${pl.tierId}">
              ${escapeHtml(pl.playerName)}<span class="s">${pl.mmr == null ? "" : Math.round(pl.mmr)}</span>
            </button>`).join("")}
        </div>
      </div>`).join("");
  } else {
    const picks = options.picks.filter((p) => showFutures || !p.isFuture);
    const byTier = groupBy(picks, (p) => p.tier);
    body = Object.entries(byTier).map(([tier, list]) => `
      <div class="bd-band">
        <div class="bd-bandtier">${escapeHtml(tier)}</div>
        <div class="bd-bandpicks">
          ${list.map((p) => {
            const key = `${p.tierId}:${p.round}:${p.isFuture ? "null" : p.overallNumber}`;
            const already = taken.has(key);
            const keeper = !p.isFree;
            return `
              <button class="bd-chip${already ? " taken" : ""}${keeper ? " keeper" : ""}${p.isFuture ? " fut" : ""}"
                      ${already ? "disabled" : ""}
                      data-tier="${p.tierId}" data-round="${p.round}"
                      data-overall="${p.isFuture ? "" : p.overallNumber}"
                      title="${already ? "Already on this lane" : keeper ? `Keeps ${escapeHtml(p.keeperNote)}` : ""}">
                R${p.round}<span class="s">${p.isFuture ? "fut" : p.overallNumber}</span>
              </button>`;
          }).join("")}
        </div>
      </div>`).join("");
  }

  return `
    <div class="bd-scrim" id="bd-pickscrim">
      <div class="bd-dialog bd-wide lane-${adding}" role="dialog" aria-label="Add to ${lane.label}">
        <header class="bd-dialoghead">
          <span class="bd-lanename">Add to ${lane.label}</span>
          <span class="bd-pickhint">${isPlayers ? "your roster" : "your picks — click one"}</span>
          ${isPlayers ? "" : `
            <label class="bd-futtoggle">
              <input type="checkbox" id="bd-fut" ${showFutures ? "checked" : ""} /> futures
            </label>`}
          <button class="bd-close" id="bd-pickclose" title="Close">×</button>
        </header>

        <div class="bd-bands">${body || `<p class="hint quiet">nothing to pick from</p>`}</div>

        <form class="bd-typeit" id="bd-typeit">
          <span class="bd-or">or type it</span>
          <select name="tier">
            ${data.tiers.map((t) => `<option value="${t.tierId}">${escapeHtml(t.name)}</option>`).join("")}
          </select>
          <input name="text" type="text" placeholder="e.g. 2x 4th → 3rd, or a round you want"
                 autocomplete="off" spellcheck="false" />
          <button type="submit">Add</button>
        </form>
      </div>
    </div>`;
}

function groupBy(items, key) {
  const out = {};
  for (const item of items) (out[key(item)] ??= []).push(item);
  return out;
}

function overlay() {
  const entry = data.entries.find((e) => e.entryId === editing);
  if (!entry) return "";

  return `
    <div class="bd-scrim" id="bd-scrim">
      <div class="bd-dialog lane-${entry.category}" role="dialog" aria-label="Edit board entry">
        <header class="bd-dialoghead">
          <span class="bd-tier">${escapeHtml(entry.tier)}</span>
          <span class="bd-lanename">${LANES.find((l) => l.key === entry.category)?.label ?? ""}</span>
          <button class="bd-close" id="bd-close" title="Close">×</button>
        </header>

        <label class="bd-field">
          <span>Entry</span>
          <input id="bd-text" type="text" value="${escapeHtml(entry.text)}" spellcheck="false" />
        </label>

        <div class="bd-two">
          <label class="bd-field">
            <span>Tier</span>
            <select id="bd-tier">
              ${data.tiers.map((t) =>
                `<option value="${t.tierId}"${t.tierId === entry.tierId ? " selected" : ""}>${escapeHtml(t.name)}</option>`).join("")}
            </select>
          </label>
          <label class="bd-field">
            <span>Lane</span>
            <select id="bd-lane">
              ${LANES.map((l) =>
                `<option value="${l.key}"${l.key === entry.category ? " selected" : ""}>${l.label}</option>`).join("")}
            </select>
          </label>
        </div>

        <label class="bd-field">
          <span>Notes</span>
          <textarea id="bd-note" rows="7"
            placeholder="Anything worth remembering — who's asked, what you'd accept, whether the player knows.">${escapeHtml(entry.note ?? "")}</textarea>
        </label>

        <footer class="bd-dialogfoot">
          <button id="bd-delete" class="bd-danger">Delete</button>
          <span class="bd-sp"></span>
          <button id="bd-save">Save</button>
        </footer>
      </div>
    </div>`;
}

/** Discord's limit on one message. */
const DISCORD_MAX = 2000;

/**
 * The board as a message to paste into Discord, in Discord's own formatting: a heading, then
 * each lane that has something in it, with one line per tier.
 *
 * Notes are left out on purpose. They are where a GM writes who has asked and what they
 * would accept, which is exactly what must not be posted to the people being traded with.
 */
function discordText() {
  // Text someone typed is shown as typed, not turned into bold or a heading by a stray * or _.
  const plain = (s) => String(s ?? "").replace(/([\\*_~`|])/g, "\\$1").trim();
  const lines = [`# ${plain(data.franchiseName)} — Trade Board`];

  for (const l of LANES) {
    const entries = data.entries.filter((e) => e.category === l.key);
    if (!entries.length) continue;
    lines.push("", `**${l.label}**`);
    // Tiers in the league's order, then any an entry names that the list does not have.
    const tiers = [...new Set([...data.tiers.map((t) => t.name), ...entries.map((e) => e.tier)])];
    for (const tier of tiers) {
      const mine = entries.filter((e) => e.tier === tier);
      if (mine.length) lines.push(`- **${plain(tier)}:** ${mine.map((e) => plain(e.text)).join(", ")}`);
    }
  }

  lines.push("", "-# DM me if anything here interests you.");
  return lines.join("\n");
}

function render() {
  const total = data.entries.length;
  host.innerHTML = `
    <header class="bd-bar">
      <h1>Trade Board</h1>
      <span class="bd-who">${escapeHtml(data.franchiseName)}</span>
      <span class="bd-sp"></span>
      <span class="bd-hint" id="bd-hint">${total
        ? `${total} entr${total === 1 ? "y" : "ies"} · click one to add notes`
        : "nothing on the board yet"}</span>
      <button class="pv-tab" id="bd-copy" ${total ? "" : "disabled"}
              title="Copy the board as a message to paste into Discord. Your notes are not included.">Copy for Discord</button>
    </header>
    <div class="bd-lanes">${LANES.map(lane).join("")}</div>
    ${picker()}
    ${overlay()}`;
  wire();
}

async function addEntry(payload) {
  await call("board.add", payload);
  data = await call("board.get");
  // The picker stays open so a run of picks can go in without reopening it each time.
  render();
}

function wire() {
  host.querySelector("#bd-copy")?.addEventListener("click", async (e) => {
    const button = e.currentTarget;
    const text = discordText();
    const ok = await copyText(text);
    const hint = host.querySelector("#bd-hint");
    button.textContent = ok ? "Copied" : "Could not copy";
    // Discord refuses a message over its limit, so it is said here rather than found out there.
    if (ok && hint && text.length > DISCORD_MAX)
      hint.textContent = `copied, but it is ${text.length} characters — Discord allows ${DISCORD_MAX}, so post it in two parts`;
    setTimeout(() => { if (button.isConnected) button.textContent = "Copy for Discord"; }, 2200);
  });

  host.querySelectorAll(".bd-add").forEach((b) =>
    b.addEventListener("click", async () => {
      adding = b.dataset.lane;
      editing = null;
      render();
      if (!options) {
        options = await call("board.options");
        render();
      }
    }));

  const closePicker = () => { adding = null; render(); };
  host.querySelector("#bd-pickclose")?.addEventListener("click", closePicker);
  host.querySelector("#bd-pickscrim")?.addEventListener("click", (e) => {
    if (e.target.id === "bd-pickscrim") closePicker();
  });

  host.querySelector("#bd-fut")?.addEventListener("change", (e) => {
    showFutures = e.target.checked;
    render();
  });

  host.querySelectorAll(".bd-chip[data-round]").forEach((b) =>
    b.addEventListener("click", () => addEntry({
      tierId: Number(b.dataset.tier),
      category: adding,
      text: pickText({
        round: Number(b.dataset.round),
        overallNumber: b.dataset.overall === "" ? null : Number(b.dataset.overall),
        isFuture: b.dataset.overall === ""
      }),
      round: Number(b.dataset.round),
      overallNumber: b.dataset.overall === "" ? null : Number(b.dataset.overall)
    })));

  host.querySelectorAll(".bd-chip[data-player]").forEach((b) =>
    b.addEventListener("click", () => addEntry({
      tierId: Number(b.dataset.tier),
      category: adding,
      text: b.dataset.player
    })));

  const typeIt = host.querySelector("#bd-typeit");
  if (typeIt) {
    typeIt.addEventListener("submit", async (e) => {
      e.preventDefault();
      const input = typeIt.querySelector('input[name="text"]');
      const text = input.value.trim();
      if (!text) return;
      input.value = "";
      await addEntry({
        tierId: Number(typeIt.querySelector('select[name="tier"]').value),
        category: adding,
        text
      });
    });
  }

  host.querySelectorAll(".bd-card").forEach((b) =>
    b.addEventListener("click", () => { editing = Number(b.dataset.entry); adding = null; render(); }));

  const close = () => { editing = null; render(); };
  host.querySelector("#bd-close")?.addEventListener("click", close);
  host.querySelector("#bd-scrim")?.addEventListener("click", (e) => {
    if (e.target.id === "bd-scrim") close();   // clicking the backdrop, not the dialog
  });

  host.querySelector("#bd-save")?.addEventListener("click", async () => {
    const text = host.querySelector("#bd-text").value.trim();
    if (!text) return;
    await call("board.update", {
      entryId: editing,
      text,
      note: host.querySelector("#bd-note").value,
      tierId: Number(host.querySelector("#bd-tier").value),
      category: host.querySelector("#bd-lane").value
    });
    editing = null;
    data = await call("board.get");
    render();
  });

  host.querySelector("#bd-delete")?.addEventListener("click", async () => {
    await call("board.remove", { entryId: editing });
    editing = null;
    data = await call("board.get");
    render();
  });
}

// Escape closes whichever overlay is up, which is what anyone will try first.
document.addEventListener("keydown", (e) => {
  if (e.key !== "Escape") return;
  if (editing !== null) { editing = null; render(); }
  else if (adding !== null) { adding = null; render(); }
});
