/* Command and code-block presentation + copy module (SRP):
   - Single-command pills (.hero__cmd) get a side copy button inside a unified Ubuntu-terminal capsule.
   - Multi-line & doc code blocks (<pre>) get a top-right (or vertically centered for 1-line blocks)
     copy button cleanly inside the frame.
   - Shell/CLI blocks across index, samples, and docs share the exact same Ubuntu-terminal palette
     and lightweight command/comment highlighting. Idempotent for dynamic renders (samples.js, docs.js). */
(() => {
  const ICON_COPY = '<svg viewBox="0 0 16 16" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="5.5" y="5.5" width="8" height="8" rx="1.5"/><path d="M10.5 5.5V3.75A1.25 1.25 0 0 0 9.25 2.5h-5.5A1.25 1.25 0 0 0 2.5 3.75v5.5A1.25 1.25 0 0 0 3.75 10.5H5.5"/></svg>';
  const ICON_OK = '<svg viewBox="0 0 16 16" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3.2 8.4 6.5 11.7 12.8 4.8"/></svg>';
  const ICON_WRAP = '<svg viewBox="0 0 16 16" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2.5 4h11"/><path d="M2.5 8h8.25a2.25 2.25 0 0 1 0 4.5H8"/><path d="M9.8 10.7 8 12.5l1.8 1.8"/><path d="M2.5 12h3"/></svg>';
  const SHELL_LANG = /\blanguage-(bash|sh|shell|zsh|console|powershell|pwsh|ps1|cmd)\b/i;
  const ANY_LANG = /\blanguage-[a-z0-9_+-]+\b/i;
  const SHELL_CMD_LINE = /^(\s*)(?:\$\s+)?((?:dotnet(?:\s+(?:new|tool|build|test|run|restore|pack|ef|format|user-secrets))?|dotskit(?:\s+\S+)?|git(?:\s+\S+)?|docker(?:\s+compose)?|kubectl|helm|curl|pwsh|bash|sh|export|set))\b(.*)$/;

  function isRu() {
    return document.documentElement.getAttribute("data-lang") === "ru";
  }

  function escHtml(s) {
    return s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
  }

  function isShellBlock(pre) {
    if (pre.classList.contains("rules") || pre.closest(".sample-cmds")) return true;
    const code = pre.querySelector("code");
    const cls = code ? code.className : "";
    if (SHELL_LANG.test(cls)) return true;
    if (ANY_LANG.test(cls)) return false;
    const first = (pre.textContent || "").split("\n").map((l) => l.trim()).find(Boolean) || "";
    return SHELL_CMD_LINE.test(first) || first.startsWith("# ");
  }

  function highlightShellCode(codeEl) {
    if (!codeEl || codeEl.querySelector("b, span")) return;
    const raw = (codeEl.textContent || "").replace(/\n$/, "");
    const html = raw.split("\n").map((line) => {
      const trimmed = line.trimStart();
      if (trimmed.startsWith("#")) return `<span class="c">${escHtml(line)}</span>`;
      const m = line.match(SHELL_CMD_LINE);
      if (m) return `${escHtml(m[1])}<b>${escHtml(m[2])}</b>${escHtml(m[3])}`;
      return escHtml(line);
    }).join("\n");
    codeEl.innerHTML = html;
  }

  async function writeClipboard(text) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      await navigator.clipboard.writeText(text);
      return;
    }
    const ta = document.createElement("textarea");
    ta.value = text;
    ta.setAttribute("readonly", "");
    ta.style.position = "fixed";
    ta.style.opacity = "0";
    document.body.appendChild(ta);
    ta.select();
    document.execCommand("copy");
    ta.remove();
  }

  function makeButton(getText, className) {
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = className;
    const idleLabel = () => (isRu() ? "Скопировать" : "Copy");
    const doneLabel = () => (isRu() ? "Скопировано" : "Copied");
    btn.innerHTML = ICON_COPY;
    btn.setAttribute("aria-label", idleLabel());
    btn.title = idleLabel();

    let timer = 0;
    btn.addEventListener("click", async () => {
      const text = getText().trim();
      if (!text) return;
      try {
        await writeClipboard(text);
        clearTimeout(timer);
        btn.classList.add("is-copied");
        btn.innerHTML = ICON_OK;
        btn.setAttribute("aria-label", doneLabel());
        btn.title = doneLabel();
        timer = setTimeout(() => {
          btn.classList.remove("is-copied");
          btn.innerHTML = ICON_COPY;
          btn.setAttribute("aria-label", idleLabel());
          btn.title = idleLabel();
        }, 1600);
      } catch { /* clipboard unavailable */ }
    });
    return btn;
  }

  function enhanceSingleCommands(scope) {
    for (const host of scope.querySelectorAll(".hero__cmd")) {
      if (host.dataset.copyReady === "1") continue;
      const code = host.querySelector("code");
      if (!code) continue;
      host.dataset.copyReady = "1";
      const pill = document.createElement("span");
      pill.className = "cmd-pill";
      code.replaceWith(pill);
      pill.append(code, makeButton(() => code.textContent || "", "cmd-pill__copy"));
    }
  }

  function makeWrapButton(wrapEl) {
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = "code-copy__btn code-copy__wrap";
    btn.innerHTML = ICON_WRAP;
    const label = () => (isRu() ? "Перенос строк" : "Toggle line wrap");
    btn.setAttribute("aria-label", label());
    btn.title = label();
    btn.setAttribute("aria-pressed", "false");
    btn.addEventListener("click", () => {
      const next = !wrapEl.classList.contains("is-wrapped");
      wrapEl.classList.toggle("is-wrapped", next);
      btn.setAttribute("aria-pressed", String(next));
    });
    return btn;
  }

  function enhanceCodeBlocks(scope) {
    const blocks = scope.querySelectorAll("pre.rules, .sample-cmds pre, .doc pre:not(.code)");
    for (const pre of blocks) {
      if (pre.dataset.copyReady === "1") continue;
      if (pre.closest(".mermaid")) continue;
      pre.dataset.copyReady = "1";
      const shell = isShellBlock(pre);
      const rawText = (pre.textContent || "").trim();
      const lines = rawText.split("\n");
      // Single-line shell commands everywhere render as the exact same compact .cmd-pill capsule
      if (shell && lines.length === 1 && !lines[0].trimStart().startsWith("#")) {
        const cleanCmd = rawText.replace(/^\$\s+/, "");
        const wrap = document.createElement("div");
        wrap.className = "cmd-pill--block";
        if (pre.hasAttribute("lang")) wrap.setAttribute("lang", pre.getAttribute("lang"));
        const pill = document.createElement("span");
        pill.className = "cmd-pill";
        const code = document.createElement("code");
        code.textContent = cleanCmd;
        pill.append(code, makeButton(() => cleanCmd, "cmd-pill__copy"));
        wrap.append(pill);
        pre.replaceWith(wrap);
        continue;
      }
      const wrap = document.createElement("div");
      wrap.className = "code-copy";
      if (shell) {
        wrap.classList.add("code-copy--term");
        highlightShellCode(pre.querySelector("code"));
      }
      if (lines.length === 1) wrap.classList.add("code-copy--one");
      if (pre.hasAttribute("lang")) wrap.setAttribute("lang", pre.getAttribute("lang"));
      const actions = document.createElement("div");
      actions.className = "code-copy__actions";
      if (lines.length > 1) actions.append(makeWrapButton(wrap));
      actions.append(makeButton(() => pre.textContent || "", "code-copy__btn"));
      pre.replaceWith(wrap);
      wrap.append(pre, actions);
    }
  }

  function enhance(scope = document) {
    if (!scope || !scope.querySelectorAll) return;
    enhanceSingleCommands(scope);
    enhanceCodeBlocks(scope);
  }

  window.DOTSKIT_COPY = { enhance };
  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", () => enhance(document), { once: true });
  } else {
    enhance(document);
  }
})();
