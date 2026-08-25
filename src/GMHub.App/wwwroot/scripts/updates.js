import { call, on } from "./bridge.js";

/**
 * Checks for a newer release when the app opens, and installs it on request.
 *
 * The CHECK is automatic; the INSTALL is one click. Replacing an executable out from under
 * someone who has just opened the app — possibly mid-draft, with a poll running — is not a
 * decision to make on their behalf, and an update that fails halfway is worse than being a
 * version behind. One click keeps it deliberate while still being a single action.
 *
 * The install overlays the new package and leaves everything else in the folder alone, so a
 * service-account.json sitting beside the exe survives. The download is refused unless it is
 * signed by our certificate.
 */
const el = document.getElementById("update-notice");
let latest = null;
let busy = false;

export async function checkForUpdate() {
  if (!el) return;

  let res;
  try {
    res = await call("updates.check");
  } catch {
    return;   // offline at startup is normal and must never be noisy
  }

  // Up to date, no releases yet, or the check failed — all mean "say nothing". A tester who is
  // current should see no evidence this exists.
  if (!res?.available || !res.latest) return;

  latest = res;
  paint(res.downloadUrl
    ? `update to v${res.latest}`
    : `v${res.latest} available`);

  el.title = res.downloadUrl
    ? `You have v${res.current}. Click to install v${res.latest} and restart.`
      + `\n\nYour Google key and local data are left untouched.`
      + (res.notes ? `\n\n${res.notes}` : "")
    : `You have v${res.current}. That release has no downloadable package — click to open it.`;

  el.onclick = () => (res.downloadUrl ? install() : openPage());
}

on("updates.progress", ({ stage }) => { if (busy) paint(stage); });

function paint(text) {
  el.hidden = false;
  el.textContent = text;
}

function openPage() {
  if (latest?.url) call("shell.openExternal", { url: latest.url }).catch(() => {});
}

async function install() {
  if (busy) return;
  busy = true;
  el.onclick = null;          // a second click mid-install would start a second download
  paint("starting…");

  let res;
  try {
    res = await call("updates.apply");
  } catch (err) {
    res = { ok: false, problem: err.message };
  }

  if (res.ok) {
    paint(`v${res.version} installed — restarting…`);
    return;                   // the host restarts; nothing more to do here
  }

  busy = false;
  // Say what went wrong and leave the release page reachable, rather than failing silently
  // and leaving someone to wonder whether it worked.
  paint("update failed — open the release");
  el.title = `${res.problem ?? "Unknown error."}\n\nClick to open the release page and download it by hand.`;
  el.onclick = openPage;
}
