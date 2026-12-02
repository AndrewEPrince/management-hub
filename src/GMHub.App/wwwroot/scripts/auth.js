import { call } from "./bridge.js";
import { escapeHtml } from "./roster.js";

/**
 * The Discord login in the top-right corner.
 *
 * Deliberately small: a single link when logged out, a name and "log out" when logged in.
 * Logging in happens once — the app remembers who it was told you are until you log out, so
 * there is nothing to refresh and nothing to re-enter on the next launch.
 */

const box = document.getElementById("auth-box");
let onChange = () => {};

/** Called after a login or logout, so the screen showing "your" data can reload. */
export function onAuthChanged(fn) {
  onChange = fn;
}

export async function loadAuth() {
  try {
    render(await call("auth.get"));
  } catch {
    box.textContent = "";
  }
}

function render(auth, message = "") {
  if (auth.loggedIn) {
    box.innerHTML = `<span class="auth-name">${escapeHtml(auth.name ?? "logged in")}</span>
      <button class="auth-link" id="auth-out">log out</button>`;
    box.querySelector("#auth-out").addEventListener("click", async () => {
      render(await call("auth.logout"));
      onChange();
    });
    return;
  }

  box.innerHTML = `${message ? `<span class="auth-msg">${escapeHtml(message)}</span>` : ""}
    <button class="auth-link" id="auth-in" title="Opens Discord in your browser">Log in with Discord</button>`;
  box.querySelector("#auth-in").addEventListener("click", async () => {
    box.innerHTML = `<span class="auth-msg">finish logging in in your browser…</span>`;
    try {
      render(await call("auth.login"));
      onChange();
    } catch (err) {
      render(auth, err.message);
    }
  });
}
