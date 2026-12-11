/* RiftEmulation docs - sidebar, TOC, search, anchors, copy buttons, pager.
   EDIT THE TWO LISTS BELOW (DOCS_NAV and DOCS_INDEX) when you add or rename a docs page or heading. */
(function () {
  "use strict";

  /* ===== 1. Single nav list shared by every docs page (order = prev/next order) ===== */
  var DOCS_NAV = [
    { group: "Start", pages: [
      { file: "index.html", title: "Getting started" },
      { file: "installation.html", title: "Install & first run" },
      { file: "games-folder.html", title: "Games folder & systems" }
    ] },
    { group: "Using RiftEmulation", pages: [
      { file: "controls.html", title: "Controls" },
      { file: "emulators.html", title: "Emulators" },
      { file: "themes-and-sounds.html", title: "Themes & sounds" },
      { file: "options.html", title: "Options menu" }
    ] },
    { group: "Reference", pages: [
      { file: "files-and-portable.html", title: "Files & portable mode" },
      { file: "troubleshooting.html", title: "Troubleshooting & FAQ" },
      { file: "building.html", title: "Building from source" }
    ] }
  ];

  /* ===== 2. Static search index: one entry per h2/h3 (anchor = slug of the heading text) =====
     Slug rule: lower-case, every run of characters outside a-z0-9 becomes "-", trim "-". Page-level entry: anchor "". */
  var DOCS_INDEX = [
    { page: "index.html", title: "Getting started", heading: "Getting started", anchor: "" },
    { page: "index.html", title: "Getting started", heading: "What RiftEmulation is", anchor: "what-riftemulation-is" },
    { page: "index.html", title: "Getting started", heading: "What you need", anchor: "what-you-need" },
    { page: "index.html", title: "Getting started", heading: "Get running in five steps", anchor: "get-running-in-five-steps" },
    { page: "index.html", title: "Getting started", heading: "The first-run screens", anchor: "the-first-run-screens" },
    { page: "index.html", title: "Getting started", heading: "Welcome", anchor: "welcome" },
    { page: "index.html", title: "Getting started", heading: "Where are your games?", anchor: "where-are-your-games" },
    { page: "index.html", title: "Getting started", heading: "Get the emulators", anchor: "get-the-emulators" },
    { page: "index.html", title: "Getting started", heading: "Playing, and getting back", anchor: "playing-and-getting-back" },
    { page: "index.html", title: "Getting started", heading: "Where to go next", anchor: "where-to-go-next" },

    { page: "installation.html", title: "Install & first run", heading: "Install & first run", anchor: "" },
    { page: "installation.html", title: "Install & first run", heading: "Requirements", anchor: "requirements" },
    { page: "installation.html", title: "Install & first run", heading: "Download", anchor: "download" },
    { page: "installation.html", title: "Install & first run", heading: "The unknown-publisher warning", anchor: "the-unknown-publisher-warning" },
    { page: "installation.html", title: "Install & first run", heading: "First launch", anchor: "first-launch" },
    { page: "installation.html", title: "Install & first run", heading: "The splash", anchor: "the-splash" },
    { page: "installation.html", title: "Install & first run", heading: "Welcome", anchor: "welcome" },
    { page: "installation.html", title: "Install & first run", heading: "First-run setup", anchor: "first-run-setup" },
    { page: "installation.html", title: "Install & first run", heading: "Step 1: Where are your games?", anchor: "step-1-where-are-your-games" },
    { page: "installation.html", title: "Install & first run", heading: "Step 2: Get the emulators", anchor: "step-2-get-the-emulators" },
    { page: "installation.html", title: "Install & first run", heading: "What happens during setup", anchor: "what-happens-during-setup" },
    { page: "installation.html", title: "Install & first run", heading: "Where downloads come from", anchor: "where-downloads-come-from" },
    { page: "installation.html", title: "Install & first run", heading: "The Visual C++ runtime", anchor: "the-visual-c-runtime" },
    { page: "installation.html", title: "Install & first run", heading: "Setting them up for you", anchor: "setting-them-up-for-you" },
    { page: "installation.html", title: "Install & first run", heading: "Cancelling, and when it finishes", anchor: "cancelling-and-when-it-finishes" },
    { page: "installation.html", title: "Install & first run", heading: "Skip setup and do it later", anchor: "skip-setup-and-do-it-later" },
    { page: "installation.html", title: "Install & first run", heading: "After the first run", anchor: "after-the-first-run" },
,
    { page: "games-folder.html", title: "Games folder & systems", heading: "Games folder & systems", anchor: "" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "Choosing a games folder", anchor: "choosing-a-games-folder" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "How RiftEmulation finds and sorts your games", anchor: "how-riftemulation-finds-and-sorts-your-games" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "Required subfolders", anchor: "required-subfolders" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "An example folder", anchor: "an-example-folder" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "Systems and file types", anchor: "systems-and-file-types" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "Nintendo 3DS: decrypted copies only", anchor: "nintendo-3ds-decrypted-copies-only" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "Switch 2, not the original Switch", anchor: "switch-2-not-the-original-switch" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "PlayStation 2 is not supported", anchor: "playstation-2-is-not-supported" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "Incompatible games", anchor: "incompatible-games" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "Needs setup", anchor: "needs-setup" },
    { page: "games-folder.html", title: "Games folder & systems", heading: "Refreshing the shelf", anchor: "refreshing-the-shelf" },
,
    { page: "controls.html", title: "Controls", heading: "Controls", anchor: "" },
    { page: "controls.html", title: "Controls", heading: "Controller or keyboard", anchor: "controller-or-keyboard" },
    { page: "controls.html", title: "Controls", heading: "Navigating the launcher", anchor: "navigating-the-launcher" },
    { page: "controls.html", title: "Controls", heading: "Quitting a game", anchor: "quitting-a-game" },
    { page: "controls.html", title: "Controls", heading: "The keyboard layout", anchor: "the-keyboard-layout" },
    { page: "controls.html", title: "Controls", heading: "Mouse in games", anchor: "mouse-in-games" },
    { page: "controls.html", title: "Controls", heading: "How it switches", anchor: "how-it-switches" },
    { page: "controls.html", title: "Controls", heading: "Controls for each system", anchor: "controls-for-each-system" },
    { page: "controls.html", title: "Controls", heading: "Switch 2 and Lichii", anchor: "switch-2-and-lichii" },
    { page: "controls.html", title: "Controls", heading: "Known limits", anchor: "known-limits" },
,
    { page: "emulators.html", title: "Emulators", heading: "Emulators", anchor: "" },
    { page: "emulators.html", title: "Emulators", heading: "What is set up for you", anchor: "what-is-set-up-for-you" },
    { page: "emulators.html", title: "Emulators", heading: "Cemu", anchor: "cemu" },
    { page: "emulators.html", title: "Emulators", heading: "Dolphin", anchor: "dolphin" },
    { page: "emulators.html", title: "Emulators", heading: "RetroArch", anchor: "retroarch" },
    { page: "emulators.html", title: "Emulators", heading: "PPSSPP", anchor: "ppsspp" },
    { page: "emulators.html", title: "Emulators", heading: "Azahar", anchor: "azahar" },
    { page: "emulators.html", title: "Emulators", heading: "Lichii", anchor: "lichii" },
    { page: "emulators.html", title: "Emulators", heading: "Downloads and hash checks", anchor: "downloads-and-hash-checks" },
    { page: "emulators.html", title: "Emulators", heading: "Adding and removing emulators", anchor: "adding-and-removing-emulators" },
,
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Themes & sounds", anchor: "" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Themes", anchor: "themes" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Rift", anchor: "rift" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Amethyst", anchor: "amethyst" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Bubblegum", anchor: "bubblegum" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Eclipse", anchor: "eclipse" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Ember", anchor: "ember" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Emerald", anchor: "emerald" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Glacier", anchor: "glacier" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Royal", anchor: "royal" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Sunforge", anchor: "sunforge" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Switching themes", anchor: "switching-themes" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Backdrops", anchor: "backdrops" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Sound packs", anchor: "sound-packs" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Changing the sound settings", anchor: "changing-the-sound-settings" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "The 15 sound cues", anchor: "the-15-sound-cues" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Add your own theme or sound pack", anchor: "add-your-own-theme-or-sound-pack" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Where the files go", anchor: "where-the-files-go" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Writing a theme", anchor: "writing-a-theme" },
    { page: "themes-and-sounds.html", title: "Themes & sounds", heading: "Writing a sound pack", anchor: "writing-a-sound-pack" },
,
    { page: "options.html", title: "Options menu", heading: "Options menu", anchor: "" },
    { page: "options.html", title: "Options menu", heading: "Opening Options", anchor: "opening-options" },
    { page: "options.html", title: "Options menu", heading: "The main page", anchor: "the-main-page" },
    { page: "options.html", title: "Options menu", heading: "Themes", anchor: "themes" },
    { page: "options.html", title: "Options menu", heading: "Sound", anchor: "sound" },
    { page: "options.html", title: "Options menu", heading: "Emulators", anchor: "emulators" },
    { page: "options.html", title: "Options menu", heading: "Controls", anchor: "controls" },
    { page: "options.html", title: "Options menu", heading: "Games folder", anchor: "games-folder" },
    { page: "options.html", title: "Options menu", heading: "Refresh games", anchor: "refresh-games" },
    { page: "options.html", title: "Options menu", heading: "Open games folder", anchor: "open-games-folder" },
    { page: "options.html", title: "Options menu", heading: "Fullscreen", anchor: "fullscreen" },
    { page: "options.html", title: "Options menu", heading: "Credits", anchor: "credits" },
    { page: "options.html", title: "Options menu", heading: "Quit RiftEmulation", anchor: "quit-riftemulation" },
,
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Files & portable mode", anchor: "" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Where RiftEmulation keeps things", anchor: "where-riftemulation-keeps-things" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Folder layout", anchor: "folder-layout" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Portable mode", anchor: "portable-mode" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "A custom data folder", anchor: "a-custom-data-folder" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "settings.json", anchor: "settings-json" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "library.json", anchor: "library-json" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Cover art", anchor: "cover-art" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Resetting, uninstalling and backups", anchor: "resetting-uninstalling-and-backups" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Start setup again", anchor: "start-setup-again" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Uninstall", anchor: "uninstall" },
    { page: "files-and-portable.html", title: "Files & portable mode", heading: "Backups", anchor: "backups" },
,
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "Troubleshooting & FAQ", anchor: "" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "Windows warns about an unknown publisher", anchor: "windows-warns-about-an-unknown-publisher" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "My game is not on the shelf", anchor: "my-game-is-not-on-the-shelf" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "A game says Incompatible", anchor: "a-game-says-incompatible" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "A game says Needs setup", anchor: "a-game-says-needs-setup" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "Setup did not finish", anchor: "setup-did-not-finish" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "A game does not start", anchor: "a-game-does-not-start" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "Controller problems", anchor: "controller-problems" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "Frequently asked questions", anchor: "frequently-asked-questions" },
    { page: "troubleshooting.html", title: "Troubleshooting & FAQ", heading: "Still stuck?", anchor: "still-stuck" },
,
    { page: "building.html", title: "Building from source", heading: "Building from source", anchor: "" },
    { page: "building.html", title: "Building from source", heading: "Requirements", anchor: "requirements" },
    { page: "building.html", title: "Building from source", heading: "Build", anchor: "build" },
    { page: "building.html", title: "Building from source", heading: "Debug builds", anchor: "debug-builds" },
    { page: "building.html", title: "Building from source", heading: "Project layout", anchor: "project-layout" },
    { page: "building.html", title: "Building from source", heading: "Regenerating the sound packs", anchor: "regenerating-the-sound-packs" },
    { page: "building.html", title: "Building from source", heading: "Continuous integration", anchor: "continuous-integration" },
    { page: "building.html", title: "Building from source", heading: "Contributing", anchor: "contributing" }
  ];

  var REPO = (window.RIFT_DATA && window.RIFT_DATA.repo) || "https://github.com/solucent-b/RiftEmulation";
  var root = (document.body && document.body.dataset.root) || "../";
  function $(s, c) { return (c || document).querySelector(s); }
  function $$(s, c) { return Array.prototype.slice.call((c || document).querySelectorAll(s)); }
  function esc(s) { return String(s == null ? "" : s).replace(/[&<>"']/g, function (c) { return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]; }); }
  function slug(t) { return String(t).toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, ""); }
  var file = (location.pathname.split("/").pop() || "index.html").toLowerCase();
  var flat = []; DOCS_NAV.forEach(function (g) { g.pages.forEach(function (p) { flat.push(p); }); });

  function boot() {
    var article = $(".prose"); if (!article) return;

    /* --- heading anchors (ids) --- */
    var used = {};
    $$("h2, h3, h4", article).forEach(function (h) {
      if (!h.id) { var s = slug(h.textContent) || "section", base = s, n = 2; while (used[s] || document.getElementById(s)) s = base + "-" + n++; h.id = s; }
      used[h.id] = 1;
      var a = document.createElement("a"); a.className = "heading-anchor"; a.href = "#" + h.id; a.setAttribute("aria-label", "Link to this section"); a.textContent = "#"; h.appendChild(a);
    });

    /* --- tables + code blocks --- */
    $$("table", article).forEach(function (t) { if (!t.parentNode.classList.contains("table-wrap")) { var w = document.createElement("div"); w.className = "table-wrap"; t.parentNode.insertBefore(w, t); w.appendChild(t); } });
    $$("pre", article).forEach(function (pre) {
      if (pre.parentNode.classList.contains("code-block")) return;
      var w = document.createElement("div"); w.className = "code-block"; pre.parentNode.insertBefore(w, pre); w.appendChild(pre);
      var code = $("code", pre), lang = pre.getAttribute("data-lang") || (code && (code.className.match(/language-(\w+)/) || [])[1]) || "";
      if (lang) { var l = document.createElement("span"); l.className = "code-lang"; l.textContent = lang; w.appendChild(l); }
      var b = document.createElement("button"); b.type = "button"; b.className = "copy-btn"; b.textContent = "Copy"; b.setAttribute("aria-label", "Copy code to clipboard");
      b.addEventListener("click", function () {
        var txt = pre.innerText.replace(/\n$/, "");
        function ok() { b.textContent = "Copied"; b.classList.add("copied"); setTimeout(function () { b.textContent = "Copy"; b.classList.remove("copied"); }, 1500); }
        if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(txt).then(ok, function () {});
        else { var ta = document.createElement("textarea"); ta.value = txt; document.body.appendChild(ta); ta.select(); try { document.execCommand("copy"); ok(); } catch (e) { /* ignore */ } ta.remove(); }
      });
      w.insertBefore(b, w.firstChild);
    });

    /* --- sidebar --- */
    var side = $("[data-docs-sidebar]");
    if (side) {
      var nav = DOCS_NAV.map(function (g) {
        return "<h5>" + esc(g.group) + "</h5><ul>" + g.pages.map(function (p) { return '<li><a href="' + p.file + '"' + (p.file === file ? ' aria-current="page"' : "") + ">" + esc(p.title) + "</a></li>"; }).join("") + "</ul>";
      }).join("");
      var ver = (window.RIFT_DATA && window.RIFT_DATA.version) || "";
      side.innerHTML =
        '<div class="docs-search" role="search"><label class="sr-only" for="docs-q">Search the docs</label>' +
        '<input id="docs-q" type="search" placeholder="Search docs" autocomplete="off" aria-controls="docs-results" aria-expanded="false"><span class="key-hint"><kbd>/</kbd></span>' +
        '<div class="docs-results" id="docs-results" role="listbox" aria-label="Search results"></div></div>' +
        '<nav class="docs-nav" aria-label="Documentation">' + nav +
        '<h5>More</h5><ul><li><a href="' + root + 'credits.html">Credits</a></li><li><a href="' + root + 'changelog.html">Changelog</a></li><li><a href="' + esc(REPO) + '" target="_blank" rel="noopener">GitHub</a></li></ul></nav>' +
        (ver ? '<p class="muted small mt-2">Docs for RiftEmulation v' + esc(ver) + "</p>" : "");
      initSearch(side);
    }

    /* --- mobile drawer --- */
    var main = $(".docs-main");
    if (main && side) {
      var bar = document.createElement("div"); bar.className = "docs-mobilebar";
      bar.innerHTML = '<button class="btn btn-sm" type="button" aria-expanded="false" aria-controls="docs-sidebar"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true"><path d="M4 7h16M4 12h16M4 17h10"/></svg>Docs menu</button>';
      main.insertBefore(bar, main.firstChild); side.id = "docs-sidebar";
      var scrim = document.createElement("div"); scrim.className = "docs-scrim"; document.body.appendChild(scrim);
      var btn = $("button", bar);
      function set(o) { side.classList.toggle("open", o); scrim.classList.toggle("open", o); btn.setAttribute("aria-expanded", String(o)); }
      btn.addEventListener("click", function () { set(!side.classList.contains("open")); });
      scrim.addEventListener("click", function () { set(false); });
      side.addEventListener("click", function (e) { if (e.target.closest(".docs-nav a")) set(false); });
      document.addEventListener("keydown", function (e) { if (e.key === "Escape") set(false); });
    }

    /* --- TOC + scroll spy --- */
    var toc = $("[data-docs-toc]"), hs = $$("h2, h3", article);
    if (toc && hs.length) {
      toc.innerHTML = '<h5>On this page</h5><ul>' + hs.map(function (h) { return '<li><a href="#' + h.id + '" class="' + (h.tagName === "H3" ? "sub" : "") + '">' + esc(h.textContent.replace(/#$/, "")) + "</a></li>"; }).join("") + "</ul>";
      var links = $$("a", toc), cur = null;
      function spy() {
        var y = 110, idx = 0;
        for (var i = 0; i < hs.length; i++) { if (hs[i].getBoundingClientRect().top - y <= 0) idx = i; }
        if (window.innerHeight + window.scrollY >= document.body.scrollHeight - 4) idx = hs.length - 1;
        if (links[idx] !== cur) { if (cur) cur.classList.remove("active"); cur = links[idx]; cur.classList.add("active"); }
      }
      var raf = 0; window.addEventListener("scroll", function () { if (!raf) raf = requestAnimationFrame(function () { raf = 0; spy(); }); }, { passive: true }); spy();
    } else if (toc) toc.hidden = true;

    /* --- pager + edit link --- */
    var pager = $("[data-docs-pager]"), i = -1;
    flat.forEach(function (p, n) { if (p.file === file) i = n; });
    if (pager && i >= 0) {
      var prev = flat[i - 1], next = flat[i + 1];
      pager.className = "docs-pager";
      pager.innerHTML = (prev ? '<a class="prev" href="' + prev.file + '" rel="prev"><small>Previous</small><b>' + esc(prev.title) + "</b></a>" : "<span></span>") +
        (next ? '<a class="next" href="' + next.file + '" rel="next"><small>Next</small><b>' + esc(next.title) + "</b></a>" : "");
    }
    var edit = $("[data-docs-edit]");
    if (edit) edit.innerHTML = '<a href="' + esc(REPO) + "/blob/main/website/docs/" + esc(file) + '" target="_blank" rel="noopener">Edit this page on GitHub</a>';
  }

  /* --- search --- */
  function initSearch(side) {
    var q = $("#docs-q", side), box = $("#docs-results", side), sel = -1, items = [];
    function hl(text, terms) { var out = esc(text); terms.forEach(function (t) { if (t) out = out.replace(new RegExp("(" + t.replace(/[.*+?^${}()|[\]\\]/g, "\\$&") + ")", "ig"), "<mark>$1</mark>"); }); return out; }
    function run() {
      var terms = q.value.toLowerCase().split(/\s+/).filter(Boolean);
      if (!terms.length) { box.classList.remove("open"); q.setAttribute("aria-expanded", "false"); return; }
      var scored = [];
      DOCS_INDEX.forEach(function (e) {
        var h = e.heading.toLowerCase(), p = e.title.toLowerCase(), s = 0, ok = true;
        terms.forEach(function (t) { if (h.indexOf(t) === 0) s += 4; else if (h.indexOf(t) >= 0) s += 3; else if (p.indexOf(t) >= 0) s += 1; else ok = false; });
        if (ok) { if (!e.anchor) s += 0.5; scored.push([s, e]); }
      });
      scored.sort(function (a, b) { return b[0] - a[0]; });
      items = scored.slice(0, 9).map(function (x) { return x[1]; });
      box.innerHTML = items.length ? items.map(function (e, i) { return '<a role="option" href="' + e.page + (e.anchor ? "#" + e.anchor : "") + '" data-i="' + i + '">' + hl(e.heading, terms) + "<small>" + esc(e.anchor ? e.title : "Page") + "</small></a>"; }).join("") : '<div class="none">No matches</div>';
      box.classList.add("open"); q.setAttribute("aria-expanded", "true"); sel = items.length ? 0 : -1; mark();
    }
    function mark() { $$("a", box).forEach(function (a, i) { a.classList.toggle("sel", i === sel); a.setAttribute("aria-selected", String(i === sel)); }); }
    q.addEventListener("input", run); q.addEventListener("focus", run);
    q.addEventListener("keydown", function (e) {
      if (e.key === "ArrowDown") { sel = Math.min(items.length - 1, sel + 1); mark(); e.preventDefault(); }
      else if (e.key === "ArrowUp") { sel = Math.max(0, sel - 1); mark(); e.preventDefault(); }
      else if (e.key === "Enter" && items[sel]) { var a = $$("a", box)[sel]; if (a) location.href = a.href; }
      else if (e.key === "Escape") { q.value = ""; box.classList.remove("open"); q.blur(); }
    });
    document.addEventListener("click", function (e) { if (!e.target.closest(".docs-search")) box.classList.remove("open"); });
    document.addEventListener("keydown", function (e) {
      var typing = e.target && /^(input|textarea|select)$/i.test(e.target.tagName) || (e.target && e.target.isContentEditable);
      if ((e.key === "k" || e.key === "K") && (e.ctrlKey || e.metaKey)) { e.preventDefault(); openSide(); q.focus(); q.select(); }
      else if (e.key === "/" && !typing && !e.ctrlKey && !e.metaKey && !e.altKey) { e.preventDefault(); openSide(); q.focus(); }
    });
    function openSide() { if (window.innerWidth <= 900) { side.classList.add("open"); var s = $(".docs-scrim"); if (s) s.classList.add("open"); } }
  }

  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", boot); else boot();
  window.RiftDocs = { nav: DOCS_NAV, index: DOCS_INDEX, slug: slug };
})();
