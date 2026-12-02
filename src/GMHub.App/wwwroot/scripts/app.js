import { call } from "./bridge.js";
import { loadSyncState, onSyncFinished } from "./sync.js";
import { loadSettingsView, loadSheetSettings, loadFlags, loadCredential } from "./settings.js";
import { loadRosterView } from "./roster.js";
import { loadTradeView } from "./trade.js";
import { loadBoardView } from "./board.js";
import { loadPlayersView } from "./players.js";
import { loadSeasonView } from "./season.js";
import { loadTryoutView } from "./tryout.js";
import { loadDraftView } from "./draft.js";
import { stopWatch } from "./draftwatch.js";
import { checkForUpdate } from "./updates.js";
import { loadInvitesView } from "./invites.js";
import { loadLonglistView } from "./longlist.js";
import { loadAuth, onAuthChanged } from "./auth.js";

const statusEl = document.getElementById("bridge-status");
const versionEl = document.getElementById("app-version");

async function checkBridge() {
  try {
    const { reply, servedAtUtc, version } = await call("ping");
    // The version comes from the assembly, so a debug build genuinely reports 0.0.0 rather
    // than a hand-typed number that would drift from what was actually released.
    versionEl.textContent = version ? `v${version}` : "";
    statusEl.textContent = `bridge connected — ${reply} @ ${servedAtUtc}`;
    statusEl.classList.add("ok");
  } catch (err) {
    statusEl.textContent = `bridge error — ${err.message}`;
    statusEl.classList.add("error");
  }
}

/**
 * One loader per view, rather than a chain of ifs per nav level. The nav is two levels deep
 * now, and duplicating that dispatch is how one level ends up quietly missing a view.
 */
const LOADERS = {
  roster: loadRosterView,
  longlist: loadLonglistView,
  trade: loadTradeView,
  board: loadBoardView,
  players: loadPlayersView,
  season: loadSeasonView,
  tryout: loadTryoutView,
  draft: loadDraftView,
  invites: loadInvitesView,
  settings: async () => {
    await loadCredential();
    await loadSyncState();
    await loadSettingsView();
    await loadFlags();
    await loadSheetSettings();
  },
};

/** Top-level entries that open a second row rather than a view of their own. */
const GROUPS = {
  // The longlist feeds the planner — players are scouted there and sent on to a team's
  // shortlist — so the two live under one heading rather than as unrelated tabs.
  planner: ["roster", "longlist"],
  offseason: ["trade", "board", "tryout", "draft", "invites"],
};

/** Where each group was left, so coming back doesn't dump you on the first tab every time. */
const lastInGroup = { planner: "roster", offseason: "trade" };

let currentView = "roster";

function groupOf(view) {
  return Object.keys(GROUPS).find((g) => GROUPS[g].includes(view));
}

/** Screens the draft poll serves. Moving between them must not stop it. */
const DRAFT_DAY = ["draft", "invites"];

async function show(view) {
  // The poll keeps running while you move between the board and the invites — they are used
  // together, and stopping it on the way would leave the screen you arrived at stale. Leaving
  // both stops it: a ten-second network call running all week because a tab was left open is
  // not a background task anyone asked for.
  if (DRAFT_DAY.includes(currentView) && !DRAFT_DAY.includes(view)) stopWatch();

  currentView = view;
  const group = groupOf(view);

  if (group) lastInGroup[group] = view;

  document.querySelectorAll("#main-nav button").forEach((b) =>
    b.classList.toggle("active", group ? b.dataset.group === group : b.dataset.view === view));

  const sub = document.getElementById("sub-nav");
  sub.hidden = !group;
  // One second row serves every group, showing only the open group's own tabs.
  sub.querySelectorAll("button").forEach((b) => {
    b.hidden = !group || !GROUPS[group].includes(b.dataset.view);
    b.classList.toggle("active", b.dataset.view === view);
  });

  document.querySelectorAll(".view").forEach((v) => v.classList.remove("active"));
  document.getElementById(`view-${view}`)?.classList.add("active");

  // Every view except the roster opens at the top rather than inheriting the last one's scroll.
  if (view !== "roster") document.getElementById("content").scrollTop = 0;

  await LOADERS[view]?.();
}

function wireNav() {
  document.querySelectorAll("#main-nav button, #sub-nav button").forEach((button) =>
    button.addEventListener("click", () =>
      show(button.dataset.group ? lastInGroup[button.dataset.group] : button.dataset.view)));
}

/** Which view is on screen, so a background sync refreshes the right one. */
function activeView() {
  return currentView;
}

// A sync that finished on the timer leaves whatever is on screen a step behind, so the
// active view reloads itself. Settings and Tryouts are left alone — both hold text someone
// may be part-way through typing, and a background reload would throw it away. Neither reads
// anything a sync changes often enough to be worth that.
onSyncFinished(() => {
  if (activeView() === "roster") loadRosterView();
  if (activeView() === "trade") loadTradeView();
  if (activeView() === "board") loadBoardView();
  if (activeView() === "players") loadPlayersView();
  if (activeView() === "season") loadSeasonView();
});

// Logging in or out changes whose scouting the longlist shows as "mine".
onAuthChanged(() => { if (activeView() === "longlist") loadLonglistView(); });

checkBridge();
loadAuth();
checkForUpdate();
wireNav();
show("roster");
loadSyncState();

