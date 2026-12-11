/* RiftEmulation website: shared header and footer. Reads window.RIFT_DATA (data.js). */
(function () {
  "use strict";
  var D = window.RIFT_DATA || { credits: { projects: [] }, repo: "https://github.com/solucent-b/RiftEmulation", releasesUrl: "https://github.com/solucent-b/RiftEmulation/releases/latest", version: "" };
  var root = (document.body && document.body.dataset.root) || "";

  function $(s, c) { return (c || document).querySelector(s); }
  function esc(s) { return String(s == null ? "" : s).replace(/[&<>"']/g, function (c) { return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]; }); }

  var MENU_ICON = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true"><path d="M4 7h16M4 12h16M4 17h16"/></svg>';
  var NAV = [
    ["Docs", "docs/index.html", "docs"],
    ["Features", "index.html#features", ""],
    ["Systems", "index.html#systems", ""],
    ["Credits", "credits.html", "credits"],
    ["Changelog", "changelog.html", "changelog"]
  ];

  function currentKey() {
    var p = (document.body.dataset.page || "").toLowerCase();
    return p || "home";
  }

  function renderHeader() {
    var host = $("[data-site-header]"); if (!host) return;
    host.classList.add("site-header");
    var key = currentKey(), onLanding = key === "home";
    var links = NAV.map(function (n) {
      var href = n[1];
      href = onLanding && href.indexOf("index.html#") === 0 ? href.slice(10) : root + href;
      var cur = n[2] && n[2] === key ? ' aria-current="page"' : "";
      return '<li><a href="' + href + '"' + cur + ">" + n[0] + "</a></li>";
    }).join("");
    links += '<li><a href="' + esc(D.repo) + '" target="_blank" rel="noopener">GitHub</a></li>';
    host.innerHTML =
      '<div class="hdr-inner">' +
      '<a class="brand" href="' + root + 'index.html"><img src="' + root + 'assets/img/logo-512.png" alt="" width="28" height="28"><span>RiftEmulation</span></a>' +
      '<nav class="site-nav" id="site-nav" aria-label="Main"><ul>' + links + "</ul></nav>" +
      '<div class="hdr-tools">' +
      '<a class="btn btn-primary" href="' + esc(D.releasesUrl) + '" target="_blank" rel="noopener">Download</a>' +
      '<button class="nav-burger" type="button" aria-expanded="false" aria-controls="site-nav">' + MENU_ICON + '<span class="sr-only">Menu</span></button>' +
      "</div></div>";

    var burger = $(".nav-burger", host), nav = $("#site-nav", host);
    function closeNav() { nav.classList.remove("open"); burger.setAttribute("aria-expanded", "false"); }
    burger.addEventListener("click", function (e) { e.stopPropagation(); var o = nav.classList.toggle("open"); burger.setAttribute("aria-expanded", String(o)); });
    nav.addEventListener("click", function (e) { if (e.target.closest("a")) closeNav(); });
    document.addEventListener("click", function (e) { if (!e.target.closest(".site-header")) closeNav(); });
    document.addEventListener("keydown", function (e) { if (e.key === "Escape") closeNav(); });
  }

  function renderFooter() {
    var host = $("[data-site-footer]"); if (!host) return;
    host.classList.add("site-footer");
    var credit = (D.credits.projects || []).filter(function (p) { return p.name !== "libretro" && p.name !== "7-Zip"; })
      .map(function (p) { return '<a href="' + esc(p.url) + '" target="_blank" rel="noopener">' + esc(p.name) + "</a>"; });
    credit.splice(credit.length - 1, 0, '<a href="https://www.libretro.com" target="_blank" rel="noopener">libretro</a>');
    var credit2 = credit.slice(0, -1).join(", ") + ", and " + credit[credit.length - 1];
    host.innerHTML =
      '<div class="container"><div class="footer-grid">' +
      '<div><a class="brand" href="' + root + 'index.html"><img src="' + root + 'assets/img/logo-512.png" alt="" width="28" height="28"><span>RiftEmulation</span></a>' +
      '<p>One launcher for all your game emulators. Includes no games, keys or firmware.</p></div>' +
      '<div><h4>Site</h4><ul><li><a href="' + root + 'index.html">Home</a></li><li><a href="' + root + 'docs/index.html">Documentation</a></li><li><a href="' + root + 'credits.html">Credits</a></li><li><a href="' + root + 'changelog.html">Changelog</a></li></ul></div>' +
      '<div><h4>Project</h4><ul><li><a href="' + esc(D.repo) + '" target="_blank" rel="noopener">Source on GitHub</a></li><li><a href="' + esc(D.releasesUrl) + '" target="_blank" rel="noopener">Download v' + esc(D.version) + '</a></li><li><a href="' + esc(D.repo) + '/issues" target="_blank" rel="noopener">Report an issue</a></li></ul></div>' +
      '</div><div class="footer-fine">' +
      "<p>All credit for emulation goes to the authors of " + credit2 + ". RiftEmulation only starts these projects and is not affiliated with any of them.</p>" +
      "<p>RiftEmulation is not affiliated with, endorsed by or sponsored by Nintendo, Sony, Sega or any emulator project. All trademarks and product names belong to their respective owners and are used here only to describe compatibility, as plain text.</p>" +
      "<p><strong>Use only games you own.</strong> RiftEmulation includes no games, keys or firmware, and does not download any.</p>" +
      '<p>Source code: <a href="' + esc(D.repo) + '" target="_blank" rel="noopener">' + esc(D.repo.replace("https://", "")) + "</a></p>" +
      "</div></div>";
  }

  function boot() { renderHeader(); renderFooter(); }
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", boot); else boot();
})();
