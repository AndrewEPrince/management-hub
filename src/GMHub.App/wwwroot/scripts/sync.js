import { call, on } from "./bridge.js";

const runButton = document.getElementById("sync-run");
const resultEl = document.getElementById("sync-result");
const progressEl = document.getElementById("sync-progress");
const barEl = progressEl.querySelector(".bar");
const stepEl = progressEl.querySelector(".step");
const pctEl = progressEl.querySelector(".pct");
const autoBox = document.getElementById("sync-auto");
const autoNote = document.getElementById("sync-auto-note");
const statusEl = document.getElementById("sync-status");

// A sync can start without anyone pressing the button — on launch, or on the timer — so the
// UI is driven by events from the host rather than by the click handler.
let lastSyncUtc = null;
const listeners = new Set();

/** Lets other views refresh themselves when fresh data lands. */
export function onSyncFinished(fn) {
  listeners.add(fn);
}

function ago(iso) {
  if (!iso) return "never";
  const seconds = Math.max(0, (Date.now() - new Date(iso).getTime()) / 1000);
  if (seconds < 90) return "just now";
  const minutes = Math.round(seconds / 60);
  if (minutes < 60) return `${minutes} min ago`;
  const hours = Math.round(minutes / 60);
  return hours < 24 ? `${hours} h ago` : `${Math.round(hours / 24)} d ago`;
}

function paintStatus(text) {
  if (statusEl) statusEl.textContent = text;
}

function idleStatus() {
  paintStatus(`synced ${ago(lastSyncUtc)}`);
}

/** Highest percentage shown this run, so out-of-order reports can't rewind the bar. */
let highWater = 0;

function showRunning(trigger) {
  highWater = 0;
  runButton.disabled = true;
  runButton.textContent = "Syncing…";
  resultEl.textContent = "";
  resultEl.classList.remove("error");

  progressEl.hidden = false;
  progressEl.classList.remove("done", "failed");
  barEl.style.width = "0%";
  stepEl.textContent = trigger === "manual" ? "starting…" : `starting (${trigger})…`;
  pctEl.textContent = "0%";
  paintStatus("syncing…");
}

function showFinished(payload) {
  const { ran, skippedBecause, tabsSynced, warnings, errors, sbvNote, futuresNote, error } = payload;

  runButton.disabled = false;
  runButton.textContent = "Sync now";

  if (!ran) {
    // Either another sync was already going, or this one failed outright.
    progressEl.classList.add(error ? "failed" : "done");
    stepEl.textContent = error ? "failed" : "skipped";
    if (error || skippedBecause) {
      resultEl.textContent = error ? `sync failed: ${error}` : skippedBecause;
      resultEl.classList.toggle("error", Boolean(error));
    }
    idleStatus();
    return;
  }

  barEl.style.width = "100%";
  pctEl.textContent = "100%";
  stepEl.textContent = errors.length ? "finished with problems" : "done";
  progressEl.classList.add("done");

  resultEl.textContent = [
    `synced: ${tabsSynced.join(", ") || "(none)"}`,
    ...(futuresNote ? [`futures: ${futuresNote}`] : []),
    ...(sbvNote ? [`SBV: ${sbvNote}`] : []),
    ...warnings.map((w) => `warning: ${w}`),
    ...errors.map((e) => `error: ${e}`),
  ].join("\n");
  resultEl.classList.toggle("error", errors.length > 0 && tabsSynced.length === 0);

  lastSyncUtc = new Date().toISOString();
  idleStatus();
  for (const fn of listeners) fn();
}

on("sync.started", ({ trigger }) => showRunning(trigger));

// Reports are RAISED in order but not necessarily DELIVERED in order: .NET's Progress<T>
// hands each callback to the thread pool, so two steps that finish microseconds apart can
// arrive swapped. The sync is fine when that happens, but a bar that visibly jumps backwards
// reads as a bug, so the width only ever advances. Reset in showRunning for the next run.
on("sync.progress", ({ step, totalSteps, label, fraction }) => {
  const pct = Math.round(fraction * 100);
  if (pct >= highWater) {
    highWater = pct;
    barEl.style.width = `${pct}%`;
    pctEl.textContent = `${pct}%`;
    stepEl.textContent = `${label} · step ${step} of ${totalSteps}`;
  }
});

on("sync.finished", showFinished);

runButton.addEventListener("click", async () => {
  // The host answers with the same shape the event carries, so a click during a background
  // sync comes back as "skipped" rather than starting a second one.
  try {
    showFinished(await call("sync.run"));
  } catch (err) {
    showFinished({ ran: false, error: err.message, tabsSynced: [], warnings: [], errors: [] });
  }
});

export async function loadSyncState() {
  const { running, automatic, intervalMinutes, lastSyncUtc: last } = await call("sync.state");
  lastSyncUtc = last;

  autoBox.checked = automatic;
  autoNote.textContent = automatic
    ? `On — syncs when the app opens, then about every ${intervalMinutes} minutes.`
    : "Off — data only refreshes when you press Sync now.";

  if (running) {
    runButton.disabled = true;
    runButton.textContent = "Syncing…";
    paintStatus("syncing…");
  } else {
    idleStatus();
  }

  autoBox.onchange = async () => {
    await call("sync.setAutomatic", { value: autoBox.checked });
    autoNote.textContent = autoBox.checked
      ? `On — syncs when the app opens, then about every ${intervalMinutes} minutes.`
      : "Off — data only refreshes when you press Sync now.";
  };
}

// Keeps "synced 4 min ago" honest without needing a re-render.
setInterval(() => {
  if (!runButton.disabled) idleStatus();
}, 30_000);
