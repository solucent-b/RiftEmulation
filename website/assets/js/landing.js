/* RiftEmulation landing page: theme names, systems table, sound buttons, copy button. Requires data.js. */
(function () {
  "use strict";
  var D = window.RIFT_DATA;
  if (!D) return;
  function $(s, c) { return (c || document).querySelector(s); }
  function $$(s, c) { return Array.prototype.slice.call((c || document).querySelectorAll(s)); }
  function esc(s) { return String(s == null ? "" : s).replace(/[&<>"']/g, function (c) { return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]; }); }

  /* Version text */
  $$("[data-version-text]").forEach(function (el) { el.textContent = D.version; });

  /* Theme names */
  var tn = $("#theme-names");
  if (tn) tn.innerHTML = D.themes.map(function (t) { return "<span>" + esc(t.name) + "</span>"; }).join("");

  /* Systems table */
  var sysBody = $("#sys-rows"), sysSel = $("#sys-filter");
  function folderText(s) {
    if (s.subfolder) {
      var ext = s.subfolderExtensions.join(" ");
      return "Subfolder <code>" + esc(s.subfolder) + "</code> for " + esc(ext);
    }
    return "Any";
  }
  function typesText(s) {
    var t = s.extensions.map(function (x) { return "<code>" + esc(x) + "</code>"; }).join(" ");
    if (s.acceptsZip) t += (t ? " " : "") + "<span class=\"muted\">or in a zip</span>";
    return t || '<span class="muted">see folder</span>';
  }
  function renderSystems() {
    var id = sysSel.value;
    sysBody.innerHTML = D.systems.filter(function (s) { return !id || s.emulatorId === id; }).map(function (s) {
      return "<tr><td>" + esc(s.name) + "</td><td>" + esc(s.emulator) + "</td><td>" + typesText(s) + "</td><td>" + folderText(s) + "</td></tr>";
    }).join("");
  }
  if (sysBody && sysSel) {
    sysSel.innerHTML = '<option value="">All emulators</option>' + D.emulators.map(function (e) { return '<option value="' + esc(e.id) + '">' + esc(e.name) + "</option>"; }).join("");
    sysSel.addEventListener("change", renderSystems);
    renderSystems();
  }

  /* Sound packs */
  var CUES = ["startup", "move", "select", "launch"], current = null;
  var sHost = $("#sound-packs");
  if (sHost) {
    sHost.innerHTML = D.soundPacks.map(function (p) {
      var btns = CUES.map(function (c) {
        var snd = p.sounds.filter(function (s) { return s.cue === c; })[0];
        return snd ? '<button class="btn btn-ghost btn-sm" type="button" data-audio="' + esc(snd.path) + '" aria-label="Play ' + esc(c) + " from the " + esc(p.name) + ' pack">' + esc(c) + "</button>" : "";
      }).join(" ");
      return '<div class="sound-pack"><h4>' + esc(p.name) + "</h4><p>" + esc(p.description) + '</p><div class="row">' + btns + "</div></div>";
    }).join("");
    sHost.addEventListener("click", function (e) {
      var b = e.target.closest("[data-audio]"); if (!b) return;
      try { if (current) current.pause(); current = new Audio(b.getAttribute("data-audio")); var pr = current.play(); if (pr && pr.catch) pr.catch(function () {}); } catch (err) { /* no audio available */ }
    });
  }

  /* Copy button */
  $$("[data-copy]").forEach(function (b) {
    b.addEventListener("click", function () {
      var pre = b.parentNode && $("pre", b.parentNode), txt = pre ? pre.innerText.replace(/\n$/, "") : b.getAttribute("data-copy");
      function ok() { b.textContent = "Copied"; b.classList.add("copied"); setTimeout(function () { b.textContent = "Copy"; b.classList.remove("copied"); }, 1500); }
      if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(txt).then(ok, function () {});
      else { var t = document.createElement("textarea"); t.value = txt; document.body.appendChild(t); t.select(); try { document.execCommand("copy"); ok(); } catch (e) { /* ignore */ } t.remove(); }
    });
  });
})();
