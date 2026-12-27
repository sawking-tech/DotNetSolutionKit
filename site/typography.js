/* Reader typography module (SRP): discrete scale presets, body/code typeface switching, and the
   settings tray mounted inside the sidebar header. Shared scale presets come from SITE.fontScales. */
(() => {
  const root = document.documentElement;
  const SITE_CFG = window.SITE || {};
  const KEY = SITE_CFG.key || "site";
  const SCALE_KEY = KEY + ".fontScale";
  const BODY_KEY = KEY + ".fontBody";
  const MONO_KEY = KEY + ".fontMono";
  const PRESETS = Array.isArray(SITE_CFG.fontScales) && SITE_CFG.fontScales.length
    ? SITE_CFG.fontScales
    : [1, 1.15, 1.25];

  function readStorage(name) {
    try { return localStorage.getItem(name); } catch { return null; }
  }

  function snapScale(raw) {
    const n = parseFloat(raw);
    if (isNaN(n)) return 1;
    let best = 1, bestDist = Infinity;
    for (const p of PRESETS) {
      const d = Math.abs(n - p);
      if (d < bestDist) { best = p; bestDist = d; }
    }
    return best;
  }

  let fontScale = snapScale(readStorage(SCALE_KEY));
  let fontBody = readStorage(BODY_KEY) || "plex";
  let fontMono = readStorage(MONO_KEY) || "plex";
  let settingsBtn = null;
  let settingsBox = null;

  function apply() {
    root.style.setProperty("--font-scale", String(fontScale));
    if (fontBody === "system" || fontBody === "serif") root.setAttribute("data-font-body", fontBody);
    else root.removeAttribute("data-font-body");
    if (fontMono === "system") root.setAttribute("data-font-mono", fontMono);
    else root.removeAttribute("data-font-mono");
    try {
      localStorage.setItem(SCALE_KEY, String(fontScale));
      localStorage.setItem(BODY_KEY, fontBody);
      localStorage.setItem(MONO_KEY, fontMono);
    } catch { /* private mode */ }
    if (!settingsBox) return;
    for (const btn of settingsBox.querySelectorAll("[data-scale]")) {
      btn.setAttribute("aria-pressed", String(Number(btn.dataset.scale) === fontScale));
    }
    for (const btn of settingsBox.querySelectorAll("[data-body]")) {
      btn.setAttribute("aria-pressed", String(btn.dataset.body === fontBody));
    }
    for (const btn of settingsBox.querySelectorAll("[data-mono]")) {
      btn.setAttribute("aria-pressed", String(btn.dataset.mono === fontMono));
    }
  }

  function isOpen() {
    return Boolean(settingsBox && !settingsBox.hidden);
  }

  function close(restoreFocus = false) {
    if (!settingsBox || settingsBox.hidden) return false;
    settingsBox.hidden = true;
    settingsBtn?.setAttribute("aria-expanded", "false");
    if (restoreFocus) settingsBtn?.focus();
    return true;
  }

  function mount() {
    if (settingsBtn) { apply(); return; }
    const head = document.querySelector("#sidebar .side-head");
    const themeBtn = document.getElementById("side-theme");
    if (!head || !themeBtn) return;

    settingsBtn = document.createElement("button");
    settingsBtn.id = "side-settings";
    settingsBtn.type = "button";
    settingsBtn.textContent = "⚙";
    settingsBtn.title = "Typography settings / Настройки шрифта";
    settingsBtn.setAttribute("aria-label", "Typography settings");
    settingsBtn.setAttribute("aria-expanded", "false");
    themeBtn.insertAdjacentElement("afterend", settingsBtn);

    const scaleButtons = PRESETS.map((p) =>
      `<button type="button" class="side-settings__btn" data-scale="${p}">${Math.round(p * 100)}%</button>`
    ).join("");

    settingsBox = document.createElement("div");
    settingsBox.className = "side-settings";
    settingsBox.hidden = true;
    settingsBox.innerHTML = `
      <div class="side-settings__row">
        <span class="side-settings__label"><span lang="en">Text size</span><span lang="ru">Размер шрифта</span></span>
        <div class="side-settings__group">${scaleButtons}</div>
      </div>
      <div class="side-settings__row">
        <span class="side-settings__label"><span lang="en">Body font</span><span lang="ru">Шрифт текста</span></span>
        <div class="side-settings__group">
          <button type="button" class="side-settings__btn" data-body="plex">IBM Plex</button>
          <button type="button" class="side-settings__btn" data-body="system"><span lang="en">System</span><span lang="ru">Системный</span></button>
          <button type="button" class="side-settings__btn" data-body="serif">Serif</button>
        </div>
      </div>
      <div class="side-settings__row">
        <span class="side-settings__label"><span lang="en">Code font</span><span lang="ru">Шрифт кода</span></span>
        <div class="side-settings__group">
          <button type="button" class="side-settings__btn" data-mono="plex">IBM Plex Mono</button>
          <button type="button" class="side-settings__btn" data-mono="system"><span lang="en">System</span><span lang="ru">Системный</span></button>
        </div>
      </div>`;
    head.insertAdjacentElement("afterend", settingsBox);

    settingsBtn.addEventListener("click", () => {
      const open = settingsBox.hidden;
      settingsBox.hidden = !open;
      settingsBtn.setAttribute("aria-expanded", String(open));
    });

    settingsBox.addEventListener("click", (e) => {
      const btn = e.target.closest("button");
      if (!btn) return;
      if (btn.dataset.scale !== undefined) {
        fontScale = snapScale(btn.dataset.scale);
        apply();
      } else if (btn.dataset.body) {
        fontBody = btn.dataset.body;
        apply();
      } else if (btn.dataset.mono) {
        fontMono = btn.dataset.mono;
        apply();
      }
    });

    apply();
  }

  window.DOTSKIT_TYPOGRAPHY = { mount, apply, isOpen, close, snapScale };
})();
