/* ==== WHAT'S NEW ==============================================================================
   Every version as a digest, from version.json - the one source the GitHub release and the package on
   nuget.org take the notes from too; the published page carries them inside, a page served straight from
   the repository asks for the file (loadReleaseNotes); a version's "ru" holds the Russian text, shown
   when the page is read in Russian. Each version is a paragraph: its headline led by its number, its points.

   The digest stands in a window of fixed height, so filling it moves nothing on the page and a short
   note leaves no hole. One loop holds the window and the field: the buttons step one version and the
   window puts it at its top, a version typed into the field - part by part between fixed dots, only
   versions that exist - moves the window to it, and any scroll puts the version at the top into the
   field. On a touch screen only the buttons move the window - a finger on it scrolls the page, so the
   page never gets stuck in the list (site.css).

   Four parts, each with one job: loading the notes, drawing the digest, the window and its buttons,
   the field. The window and the field are the shared mechanics of site/version-window.js
   (window.VersionWindow); this page draws the digest and wires the parts. */

/* The notes of the visible versions (optional trunk pre-release preview at the top, followed by released
   versions, newest first); null when they do not come. The published page has them inside, written with the
   list by scripts/build-site.py, so it asks for nothing on first paint; a page served straight from the
   repository asks for version.json. A live check against trunk/version.json keeps the preview entry current
   even when the site was published from master. */
const REPO_MATCH = (window.SITE?.repo || "").match(/github\.com\/([^/]+\/[^/]+)/);
const REPO = REPO_MATCH ? REPO_MATCH[1] : "sawking-tech/DotNetSolutionKit";
const TRUNK_RAW_URL = `https://raw.githubusercontent.com/${REPO}/trunk/version.json`;
const TRUNK_BLOB_URL = `https://github.com/${REPO}/blob/trunk/version.json`;

function previewEntries(notes) {
  if (!notes || typeof notes !== "object") return [];
  return Object.entries(notes).filter(
    ([version, note]) => version.includes("-") && note && typeof note.headline === "string" && note.headline.trim()
  );
}

function visibleNotes(notes) {
  if (!notes || typeof notes !== "object") return {};
  return Object.fromEntries(
    Object.entries(notes).filter(
      ([version, note]) => !version.includes("-") || (note && typeof note.headline === "string" && note.headline.trim())
    )
  );
}

async function fetchLivePreviews() {
  try {
    const response = await fetch(TRUNK_RAW_URL, { cache: "no-cache" });
    if (!response.ok) return { ok: false };
    const data = await response.json();
    return { ok: true, previews: previewEntries(data?.releaseNotes) };
  } catch (e) {
    return { ok: false };
  }
}

async function loadReleaseNotes() {
  const built = document.getElementById("release-notes");
  if (built) {
    try {
      return JSON.parse(built.textContent);
    } catch (e) {
      return null;
    }
  }
  try {
    const response = await fetch("version.json", { cache: "no-cache" });
    if (!response.ok) return null;
    return visibleNotes((await response.json()).releaseNotes);
  } catch (e) {
    return null;
  }
}

/* Draws every version into the list in the language asked; a version without "ru" stays English.
   A pre-release version (containing "-") carries an inline Preview (trunk) chip beside its number. */
function drawDigest(list, releaseNotes, lang) {
  list.replaceChildren(...Object.keys(releaseNotes).map((version) => {
    const notes = releaseNotes[version];
    const chosen = lang === "ru" && notes.ru && notes.ru.headline ? notes.ru : notes;
    const highlights = Array.isArray(chosen.highlights) ? chosen.highlights : [];
    const item = document.createElement("div");
    item.className = "releases__item";
    item.dataset.version = version;
    const number = document.createElement("span");
    number.className = "releases__version";
    number.textContent = "v" + version;
    const title = document.createElement("p");
    title.className = "releases__headline";
    if (version.includes("-")) {
      const chip = document.createElement("a");
      chip.className = "tag tag--wait releases__preview-tag";
      chip.href = TRUNK_BLOB_URL;
      chip.textContent = lang === "ru" ? "Превью (trunk)" : "Preview (trunk)";
      title.append(number, chip, " " + chosen.headline);
    } else {
      title.append(number, " " + chosen.headline);
    }
    item.append(title);
    if (highlights.length) {
      const points = document.createElement("ul");
      for (const point of highlights) {
        const li = document.createElement("li");
        li.textContent = point;
        points.append(li);
      }
      item.append(points);
    }
    return item;
  }));
}

/* The window and the field: the shared mechanics (site/version-window.js). */
const { scrollWindow, versionField } = window.VersionWindow;

(async () => {
  const box = document.querySelector(".releases");
  if (!box) return;
  const loaded = await loadReleaseNotes();
  if (!loaded) {
    box.classList.add("releases--failed");
    return;
  }

  const releasedEntries = Object.entries(loaded).filter(([version]) => !version.includes("-"));
  let previewList = previewEntries(loaded);
  let showPreview = false;

  const activeNotes = () => Object.fromEntries(showPreview ? [...previewList, ...releasedEntries] : releasedEntries);

  const root = document.documentElement;
  const list = box.querySelector(".releases__list");
  const previewBtn = box.querySelector(".releases__preview-toggle");
  // one loop: a scroll puts the top version into the field; the buttons and the field move the window;
  // strip pre-release labels ("-beta.1", "-rc") when mapping a version to the three numeric inputs
  let field;
  const view = scrollWindow(list, box.querySelector(".releases__up"), box.querySelector(".releases__down"), (version) => field.show(version));
  field = versionField([...box.querySelectorAll(".releases__find input")], list, Object.keys(activeNotes()), view.to, {
    cut: (key) => key.split("-")[0].split("."),
  });

  function syncPreviewButton() {
    if (!previewBtn) return;
    if (previewList.length) {
      previewBtn.hidden = false;
      previewBtn.setAttribute("aria-pressed", String(showPreview));
    } else {
      previewBtn.hidden = true;
      showPreview = false;
      previewBtn.setAttribute("aria-pressed", "false");
    }
  }

  // the version at the top stays at the top through a change of language, though the texts differ in
  // height; the panel switches the language by the attribute
  function draw(resetToTop = false) {
    const kept = resetToTop ? null : view.top()?.dataset.version;
    const notes = activeNotes();
    field.setVersions(Object.keys(notes));
    drawDigest(list, notes, root.getAttribute("data-lang"));
    if (resetToTop) {
      list.scrollTop = 0;
    } else {
      const item = kept && list.querySelector(`[data-version="${CSS.escape(kept)}"]`);
      if (item) view.place(item);
    }
    view.edges();
  }

  if (previewBtn) {
    previewBtn.addEventListener("click", () => {
      showPreview = !showPreview;
      syncPreviewButton();
      draw(true);
    });
  }

  syncPreviewButton();
  draw();
  new MutationObserver(() => draw()).observe(root, { attributes: true, attributeFilter: ["data-lang"] });

  // refresh trunk pre-release entries live without blocking first paint
  fetchLivePreviews().then((res) => {
    if (!res.ok) return;
    const wasShowing = showPreview;
    previewList = res.previews;
    syncPreviewButton();
    if (wasShowing || showPreview) draw();
  });
})();
