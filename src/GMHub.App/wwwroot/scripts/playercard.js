import { call } from "./bridge.js";
import { escapeHtml } from "./roster.js";
import { profileCard, wireProfileCard } from "./players.js";

/**
 * A player's full profile in an overlay, opened from wherever their name appears.
 *
 * The same card the Players tab shows — radar, typical output, career trend, season by season —
 * rendered by that tab's own function rather than a second copy of it, so the two cannot drift
 * apart. What changes is only the frame: an overlay you dismiss, instead of a pane you navigate
 * to and then have to find your way back from.
 *
 * Distinct from the scouting card, which answers a different question: that one leads with your
 * own tryout notes and verdict for a keeper decision. This one is the league's record.
 */

let el = null;

export async function openPlayerCard(rscId) {
  if (!rscId) return;
  mount();
  el.hidden = false;
  el.innerHTML = panel(`<p class="hint">loading…</p>`);

  let res;
  try {
    res = await call("players.profile", { rscId });
  } catch (err) {
    el.innerHTML = panel(`<p class="hint error">${escapeHtml(err.message)}</p>`);
    wireClose();
    return;
  }

  el.innerHTML = res.found
    ? panel(profileCard(res.profile, {
        actions: `<button class="pc-close" title="Close (Esc)">✕</button>`,
      }))
    // A player can be in a past season's results and no longer in the league, so this is a
    // normal outcome rather than a failure.
    : panel(`<p class="hint">No profile for this player — they may have left the league.</p>`);

  wireClose();
  wireProfileCard(el);
}

function panel(inner) {
  return `<div class="pc-panel" role="dialog" aria-label="Player profile">${inner}</div>`;
}

function wireClose() {
  el.querySelectorAll(".pc-close").forEach((b) => b.addEventListener("click", close));
}

function mount() {
  if (el) return;
  el = document.createElement("div");
  el.className = "pc-scrim";
  el.hidden = true;
  // Clicking the backdrop closes; clicking inside the panel must not.
  el.addEventListener("click", (e) => { if (e.target === el) close(); });
  document.addEventListener("keydown", (e) => { if (e.key === "Escape" && !el.hidden) close(); });
  document.body.appendChild(el);
}

function close() {
  if (el) {
    el.hidden = true;
    // Dropped so the next open shows a loading state rather than the last player looked at.
    el.innerHTML = "";
  }
}
