import { call } from "./bridge.js";

/**
 * Tells you when a newer release has been published, and gets out of the way otherwise.
 *
 * Deliberately quiet: the notice only appears when there is genuinely something newer, and
 * clicking it opens the release page rather than downloading or installing anything. Replacing
 * a running executable silently is a far bigger promise than a league tool needs to make.
 */
const el = document.getElementById("update-notice");

export async function checkForUpdate() {
  if (!el) return;

  let res;
  try {
    res = await call("updates.check");
  } catch {
    return;   // offline at startup is normal and must never be noisy
  }

  // Nothing newer, no releases yet, or the check failed — all of them mean "say nothing".
  // A tester who is already up to date should see no evidence this feature exists.
  if (!res?.available || !res.latest) return;

  el.hidden = false;
  el.textContent = `update available — v${res.latest}`;
  el.title = res.notes
    ? `You have v${res.current}. Click to open the release.\n\n${res.notes}`.slice(0, 900)
    : `You have v${res.current}. Click to open the release.`;

  el.addEventListener("click", () => {
    if (res.url) call("shell.openExternal", { url: res.url }).catch(() => {});
  }, { once: true });
}
