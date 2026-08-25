import { call } from "./bridge.js";
import { escapeHtml } from "./roster.js";
import { fillInvite, unfilledTags } from "./invitetext.js";
import { onPoll, watchState } from "./draftwatch.js";

/**
 * Draft-day server invitations.
 *
 * Replicates the Draft Planner's Server Invitations tab: a message template with {tags}, and a
 * row per drafted player with the message filled in, a copy button, a link to their Discord,
 * and whether you have invited them and whether they turned up.
 *
 * The list comes from watching who joins the franchise in the Contracts sheet. Players already
 * signed when tracking starts are recorded as a baseline rather than picks — otherwise turning
 * this on mid-preseason would present the whole returning roster as owed a welcome.
 */

let host = null;
let data = null;
let showSettings = false;

/**
 * Include the players who were already signed when tracking began. Needed whenever the app is
 * set up AFTER a draft — everyone is baseline then, so the picks list is empty and the people
 * who actually need a welcome would be unreachable.
 */
let showAll = false;
let pullMsg = null;

let unsubscribe = null;

export async function loadInvitesView() {
  host = document.getElementById("invites-content");
  if (!host) return;

  // Watching the draft updates this screen too — a pick that lands while you are here should
  // appear here, not only on the board you just left.
  unsubscribe?.();
  unsubscribe = onPoll(() => load());

  await load();
}

async function load() {
  try {
    data = await call("invites.get", { showAll });
  } catch (err) {
    host.innerHTML = `<p class="hint error">could not load — ${escapeHtml(err.message)}</p>`;
    return;
  }
  if (!data.franchiseName) {
    host.innerHTML = `<p class="hint">Set your franchise in <strong>Settings</strong> first.</p>`;
    return;
  }
  render();
}

/** Shared with the draft board, so both screens copy identical text. */
function fill(template, p) {
  return fillInvite(template, {
    player: p.playerName,
    franchise: data.franchiseName,
    prefix: data.prefix,
    gm: data.gm,
    tier: p.tier,
    team: p.team,
    discordInvite: data.discordInvite,
  });
}

function render() {
  const picks = data.picks ?? [];
  const invited = picks.filter((p) => p.invited).length;
  const joined = picks.filter((p) => p.joined).length;

  host.innerHTML = `
    <div class="iv-bar">
      <h2>Invitations<span class="iv-n">${data.franchiseName}</span></h2>
      <span class="df-sp"></span>
      <span class="iv-tally">${picks.length} ${showAll ? "on roster" : "drafted"} · ${invited} invited · ${joined} joined</span>
      ${data.baselineCount
        ? `<button class="pv-tab${showAll ? " on" : ""}" id="iv-all"
             title="${showAll ? "Show only players drafted since tracking began" : `Also show the ${data.baselineCount} already signed when tracking began`}">
             ${showAll ? "Picks only" : `Show all ${data.baselineCount}`}</button>`
        : ""}
      <button class="pv-tab" id="iv-pull" title="Pull your picks and their round/pick from the Draft Planner">Read draft board</button>
      <button class="pv-tab${showSettings ? " on" : ""}" id="iv-cog">Message &amp; settings</button>
    </div>
    ${watchState().watching
      ? `<p class="iv-live">● Watching the draft${watchState().lastPoll ? ` — checked ${escapeHtml(watchState().lastPoll)}` : ""}. New picks appear here on their own.</p>`
      : ""}
    ${pullMsg ? `<p class="iv-warn">${escapeHtml(pullMsg)}</p>` : ""}

    ${showSettings ? settings() : ""}
    ${warnings()}

    ${picks.length === 0
      ? `<p class="hint quiet">Nobody drafted yet. Press <strong>Read draft board</strong> to pull
         your picks from the Draft Planner, or <strong>Watch draft</strong> on the Draft tab to
         follow the Contracts sheet live.</p>`
      : byTier(picks)}`;
  wire();
}

function warnings() {
  const out = [];
  if (!data.discordInvite)
    out.push("No Discord invite link set — {discord invite} will stay unfilled in the message.");
  if ((data.unknownTags ?? []).length)
    out.push(`Unknown tag${data.unknownTags.length === 1 ? "" : "s"} in the template: ${data.unknownTags.join(", ")} — these are left as-is.`);
  return out.length ? `<p class="iv-warn">${out.map(escapeHtml).join(" ")}</p>` : "";
}

function settings() {
  return `
    <section class="iv-settings">
      <div class="iv-fields">
        <label>Discord invite link
          <input type="text" id="iv-link" value="${escapeHtml(data.discordInvite ?? "")}"
                 placeholder="https://discord.gg/…" autocomplete="off" spellcheck="false" /></label>
        <label>Franchise
          <input type="text" value="${escapeHtml(data.franchiseName)}" disabled
                 title="Set in Settings — it drives the rest of the app too" /></label>
        <label>Prefix
          <input type="text" id="iv-prefix" value="${escapeHtml(data.prefix ?? "")}" autocomplete="off" /></label>
        <label>GM
          <input type="text" id="iv-gm" value="${escapeHtml(data.gm ?? "")}" autocomplete="off" /></label>
      </div>

      <div class="iv-tpl">
        <div class="iv-tplhead">
          <span class="lbl">Message template</span>
          <span class="iv-tags">${(data.tags ?? []).map((t) =>
            `<code title="${escapeHtml(t.describes)}">${escapeHtml(t.tag)}</code>`).join("")}</span>
        </div>
        <textarea id="iv-template" rows="12" spellcheck="false">${escapeHtml(data.template ?? "")}</textarea>
      </div>

      <div class="iv-actions">
        <button class="pv-tab on" id="iv-save">Save</button>
        <button class="pv-tab" id="iv-reset" title="Forget the tracked list and re-baseline against the current roster">Reset tracking</button>
      </div>
    </section>`;
}

/** Tier order as the league ranks them, so the sections read top tier down. */
const TIER_ORDER = ["Legend", "Premier", "Master", "Elite", "Veteran", "Rival",
  "Challenger", "Prospect", "Contender", "Amateur"];

function byTier(picks) {
  const groups = new Map();
  for (const p of picks) {
    const key = p.tier ?? "—";
    (groups.get(key) ?? groups.set(key, []).get(key)).push(p);
  }

  // Known tiers in league order; anything unrecognised sorts last rather than vanishing.
  const order = [...groups.keys()].sort((a, b) => {
    const ia = TIER_ORDER.indexOf(a);
    const ib = TIER_ORDER.indexOf(b);
    return (ia < 0 ? 99 : ia) - (ib < 0 ? 99 : ib) || a.localeCompare(b);
  });

  return order.map((tier) => {
    const rows = groups.get(tier);
    const done = rows.filter((p) => p.joined).length;
    return `
      <section class="iv-tier">
        <h3 class="iv-th">${escapeHtml(tier)}
          <span class="iv-thn">${rows.length} · ${done} joined</span>
        </h3>
        <div class="iv-list">${rows.map(card).join("")}</div>
      </section>`;
  }).join("");
}

function card(p) {
  const message = fill(data.template, p);
  const at = p.round ? `R${p.round}${p.pick ? ` · pick ${p.pick}` : ""}` : "";

  return `
    <div class="iv-card${p.joined ? " done" : ""}">
      <div class="iv-top">
        ${at ? `<span class="iv-pick">${at}</span>` : ""}
        <span class="iv-name">${escapeHtml(p.playerName)}</span>
        <span class="iv-meta">${escapeHtml(p.team ?? "")}</span>
        <span class="df-sp"></span>
        <label class="iv-chk"><input type="checkbox" data-flag="invited" data-rsc="${escapeHtml(p.rscId)}"
          ${p.invited ? "checked" : ""} /> invited</label>
        <label class="iv-chk"><input type="checkbox" data-flag="joined" data-rsc="${escapeHtml(p.rscId)}"
          ${p.joined ? "checked" : ""} /> joined</label>
      </div>
      <div class="iv-ctl">
        <button class="iv-copy" data-msg="${escapeHtml(p.rscId)}">Copy message</button>
        ${p.discordId
          ? `<button class="iv-dm" data-discord="${escapeHtml(p.discordId)}">Open Discord</button>`
          : `<span class="iv-nodm" title="Not in the member registry">no Discord ID</span>`}
        <span class="df-sp"></span>
        <button class="iv-peek" data-peek="${escapeHtml(p.rscId)}"
                title="Show the message that would be copied">preview ▾</button>
      </div>
      <textarea class="iv-msg" data-for="${escapeHtml(p.rscId)}" rows="10" readonly hidden>${escapeHtml(message)}</textarea>
    </div>`;
}

function wire() {
  host.querySelector("#iv-cog")?.addEventListener("click", () => { showSettings = !showSettings; render(); });
  host.querySelector("#iv-all")?.addEventListener("click", () => { showAll = !showAll; load(); });

  host.querySelector("#iv-pull")?.addEventListener("click", async (e) => {
    e.currentTarget.textContent = "Reading…";
    const res = await call("invites.pullBoard", { showAll }).catch((err) => ({ ok: false, reason: err.message }));
    pullMsg = res.ok ? (res.reason ?? `Found ${res.found} of your picks.`) : (res.reason ?? "could not read");
    if (res.state) data = res.state;
    render();
  });

  // Preview stays collapsed: the message is long, and forty of them stacked open turns the
  // list into a wall of near-identical text you have to scroll past to reach the next player.
  host.querySelectorAll(".iv-peek").forEach((b) =>
    b.addEventListener("click", () => {
      const box = host.querySelector(`.iv-msg[data-for="${CSS.escape(b.dataset.peek)}"]`);
      const open = box.hidden;
      box.hidden = !open;
      b.textContent = open ? "preview ▴" : "preview ▾";
    }));

  host.querySelector("#iv-save")?.addEventListener("click", async () => {
    const res = await call("invites.save", {
      discordInvite: host.querySelector("#iv-link").value.trim(),
      prefix: host.querySelector("#iv-prefix").value.trim(),
      gm: host.querySelector("#iv-gm").value.trim(),
      template: host.querySelector("#iv-template").value,
    });
    data = res.state;
    render();
  });

  host.querySelector("#iv-reset")?.addEventListener("click", async () => {
    const res = await call("invites.reset");
    data = res.state;
    render();
  });

  host.querySelectorAll(".iv-chk input").forEach((box) =>
    box.addEventListener("change", () =>
      call("invites.setFlag", {
        rscId: box.dataset.rsc, flag: box.dataset.flag, value: box.checked,
      }).then(() => {
        const card = box.closest(".iv-card");
        if (box.dataset.flag === "joined") card.classList.toggle("done", box.checked);
      })));

  // Copy, then open their Discord — the two things you do back to back for each pick.
  host.querySelectorAll(".iv-copy").forEach((b) =>
    b.addEventListener("click", async () => {
      const box = host.querySelector(`.iv-msg[data-for="${CSS.escape(b.dataset.msg)}"]`);

      // Same guard the draft board applies: never hand over a message with tags still in it.
      const missing = unfilledTags(box.value);
      if (missing.length) {
        const was = b.textContent;
        b.textContent = `missing ${missing[0]}`;
        b.title = `Not copied — ${missing.join(", ")} could not be filled.`;
        setTimeout(() => { b.textContent = was; }, 3000);
        return;
      }

      try {
        await navigator.clipboard.writeText(box.value);
      } catch {
        // The fallback needs the field selectable, and the preview is collapsed by default —
        // select() on a hidden element copies nothing at all.
        const wasHidden = box.hidden;
        box.hidden = false;
        box.removeAttribute("readonly");
        box.select();
        document.execCommand("copy");
        box.setAttribute("readonly", "");
        box.hidden = wasHidden;
      }
      const was = b.textContent;
      b.textContent = "Copied";
      b.classList.add("ok");
      setTimeout(() => { b.textContent = was; b.classList.remove("ok"); }, 1500);

      const dm = b.parentElement.querySelector(".iv-dm");
      if (dm) dm.click();
    }));

  host.querySelectorAll(".iv-dm").forEach((b) =>
    b.addEventListener("click", () =>
      call("shell.openDiscordUser", { discordId: b.dataset.discord }).catch(() => {})));
}
