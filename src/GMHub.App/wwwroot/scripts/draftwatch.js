import { call } from "./bridge.js";

/**
 * The draft-day poll, shared by the Draft board and the Invites screen.
 *
 * It lives here rather than inside either screen because both need it and they are used
 * together: you watch the board, a pick lands, and you switch to Invites to send the welcome.
 * A timer owned by one tab would stop the moment you left it — so the screen you moved TO
 * would be the one not updating.
 *
 * One timer, many subscribers. Each screen re-reads its own data when notified, which keeps
 * this module ignorant of what either of them displays.
 */

const POLL_MS = 10_000;

const listeners = new Set();
let timer = null;
let watching = false;
let lastPoll = null;
let error = null;

export function watchState() {
  return { watching, lastPoll, error, intervalSeconds: POLL_MS / 1000 };
}

/** @returns an unsubscribe function. */
export function onPoll(fn) {
  listeners.add(fn);
  return () => listeners.delete(fn);
}

export async function pollNow() {
  try {
    const res = await call("invites.poll");
    error = res.ok ? null : (res.reason ?? "could not check");
    lastPoll = new Date().toLocaleTimeString();
  } catch (err) {
    error = err.message;
  }
  // Every subscriber, even one whose tab is hidden: re-reading is cheap and local, and it
  // means switching tabs shows current data rather than whatever was there when you left.
  for (const fn of listeners) {
    try { await fn(); } catch { /* one screen failing must not stop the others */ }
  }
}

export function startWatch() {
  if (watching) return;
  watching = true;
  pollNow();
  timer = setInterval(pollNow, POLL_MS);
}

export function stopWatch() {
  watching = false;
  clearInterval(timer);
  timer = null;
}

export function toggleWatch() {
  if (watching) stopWatch(); else startWatch();
  return watching;
}
