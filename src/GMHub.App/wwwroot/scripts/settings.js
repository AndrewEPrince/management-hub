import { call } from "./bridge.js";

const select = document.getElementById("franchise-select");
const saveButton = document.getElementById("settings-save");
const resultEl = document.getElementById("settings-result");

export async function loadSettingsView() {
  resultEl.textContent = "";
  const [{ franchises }, { ownFranchiseName }] = await Promise.all([
    call("franchises.list"),
    call("settings.get"),
  ]);

  select.innerHTML = "";
  if (franchises.length === 0) {
    select.appendChild(new Option("— run a sync first to populate this list —", ""));
  } else {
    for (const { franchiseName, gmDisplayName } of franchises) {
      const label = gmDisplayName ? `${franchiseName} (${gmDisplayName})` : franchiseName;
      select.appendChild(new Option(label, franchiseName));
    }
  }
  if (ownFranchiseName && franchises.some((f) => f.franchiseName === ownFranchiseName)) {
    select.value = ownFranchiseName;
  }
}

function renderCredential({ present, email, fileName, problem }) {
  const host = document.getElementById("cred-state");
  const parts = [];
  if (present) {
    parts.push(`<p class="cred-ok">Connected${email ? ` as <strong>${email}</strong>` : ""}.</p>`);
  } else {
    parts.push(`<p class="cred-missing">No key yet — syncing won't work.
      Drop <code>${fileName}</code> next to <code>GMHub.App.exe</code> and restart, or pick it below.</p>`);
  }
  // "cancelled" is a normal outcome of closing the picker, not something to shout about.
  if (problem && problem !== "cancelled") parts.push(`<p class="cred-problem">${problem}</p>`);
  host.innerHTML = parts.join("");
}

export async function loadCredential() {
  renderCredential(await call("settings.credential"));

  const pick = document.getElementById("cred-pick");
  pick.onclick = async () => {
    pick.disabled = true;
    try {
      renderCredential(await call("settings.pickCredential"));
    } finally {
      pick.disabled = false;
    }
  };
}

export async function loadFlags() {
  const box = document.getElementById("offseason");
  const result = document.getElementById("flags-result");
  const { tierMakerOutdated, keeperSource } = await call("settings.getFlags");
  // The stored setting is still "Tier Maker is outdated" — the same switch seen from the
  // other side — so the box shows its opposite. Keeping the stored key means nobody's
  // existing choice is lost by the relabelling.
  box.checked = !tierMakerOutdated;
  result.textContent = keeperSource
    ? `Keeper rounds currently loaded from: ${keeperSource}`
    : "No sync yet — keeper rounds not loaded.";

  box.onchange = async () => {
    await call("settings.setTierMakerOutdated", { value: !box.checked });
    result.textContent = box.checked
      ? "Saved — run a sync to load keeper rounds, tiers and MMR from the Tier Maker."
      : "Saved — run a sync to go back to the Contracts sheet.";
  };
}

export async function loadSheetSettings() {
  const host = document.getElementById("sheet-settings");
  const { sheets } = await call("settings.getSheets");
  host.innerHTML = sheets.map((s) => `
    <div class="sheet-row">
      <label for="sk-${s.key}">${s.label}</label>
      <p class="sheet-hint">${s.hint}</p>
      <div class="sheet-input">
        <input id="sk-${s.key}" type="text" value="${s.value}" spellcheck="false" data-key="${s.key}" />
        <button data-key="${s.key}">Save</button>
      </div>
    </div>`).join("");

  host.querySelectorAll("button[data-key]").forEach((btn) => {
    btn.addEventListener("click", async () => {
      const input = host.querySelector(`input[data-key="${btn.dataset.key}"]`);
      await call("settings.setSheet", { key: btn.dataset.key, value: input.value });
      btn.textContent = "Saved";
      setTimeout(() => { btn.textContent = "Save"; }, 1400);
    });
  });
}

saveButton.addEventListener("click", async () => {
  if (!select.value) {
    resultEl.textContent = "pick a franchise first";
    resultEl.classList.add("error");
    return;
  }
  await call("settings.setFranchise", { name: select.value });
  resultEl.textContent = `saved — "${select.value}" is now your franchise`;
  resultEl.classList.remove("error");
});
