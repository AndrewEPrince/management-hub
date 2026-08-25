// Thin JSON-RPC-style wrapper over the WebView2 host-message channel.
// Mirrors GMHub.App.Bridge.WebMessageRouter on the C# side: call(method, params)
// posts {id, method, params} and resolves when a matching {id, result|error} arrives.

let nextId = 1;
const pending = new Map();
const listeners = new Map();

window.chrome.webview.addEventListener("message", (event) => {
  // The host also pushes unsolicited messages, which carry `event` instead of `id`.
  const { event: name, payload, id, result, error } = event.data;
  if (name) {
    for (const fn of listeners.get(name) ?? []) fn(payload);
    return;
  }

  const entry = pending.get(id);
  if (!entry) return;
  pending.delete(id);
  if (error) entry.reject(new Error(error));
  else entry.resolve(result);
});

/** Subscribes to a host-pushed event. Returns an unsubscribe function. */
export function on(name, fn) {
  const set = listeners.get(name) ?? new Set();
  set.add(fn);
  listeners.set(name, set);
  return () => set.delete(fn);
}

export function call(method, params = {}) {
  const id = nextId++;
  return new Promise((resolve, reject) => {
    pending.set(id, { resolve, reject });
    window.chrome.webview.postMessage({ id, method, params });
  });
}
