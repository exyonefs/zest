/* Static search for the handbook.
 *
 * The index is generated at build time at /search/index.json. This file is
 * loaded only by the search page, uses no framework and makes no third-party
 * request: one same-origin fetch, then plain DOM building.
 */
(function () {
  "use strict";

  var input = document.getElementById("search-input");
  var results = document.getElementById("search-results");
  var status = document.getElementById("search-status");
  if (!input || !results || !status) return;

  var index = [];
  var ready = false;
  var timer = null;

  function escapeHtml(text) {
    return String(text == null ? "" : text)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function marked(text, terms) {
    var source = String(text == null ? "" : text);
    var lower = source.toLowerCase();
    var hits = [];
    for (var i = 0; i < terms.length; i++) {
      var term = terms[i];
      if (!term) continue;
      var from = 0;
      while (true) {
        var at = lower.indexOf(term, from);
        if (at < 0) break;
        hits.push([at, at + term.length]);
        from = at + term.length;
      }
    }
    if (!hits.length) return escapeHtml(source);
    hits.sort(function (a, b) { return a[0] - b[0]; });

    var html = "";
    var cursor = 0;
    for (var h = 0; h < hits.length; h++) {
      var start = hits[h][0];
      var end = hits[h][1];
      if (start < cursor) continue;
      html += escapeHtml(source.slice(cursor, start));
      html += "<mark>" + escapeHtml(source.slice(start, end)) + "</mark>";
      cursor = end;
    }
    return html + escapeHtml(source.slice(cursor));
  }

  function snippet(content, terms) {
    var text = String(content == null ? "" : content);
    var lower = text.toLowerCase();
    var first = -1;
    for (var i = 0; i < terms.length; i++) {
      var at = lower.indexOf(terms[i]);
      if (at >= 0 && (first < 0 || at < first)) first = at;
    }
    if (first < 0) return text.slice(0, 140);
    var start = Math.max(0, first - 50);
    var end = Math.min(text.length, first + 110);
    return (start > 0 ? "…" : "") + text.slice(start, end) + (end < text.length ? "…" : "");
  }

  function score(entry, query, terms) {
    var title = String(entry.title || "").toLowerCase();
    var body = String(entry.content || "").toLowerCase();
    for (var i = 0; i < terms.length; i++) {
      if (title.indexOf(terms[i]) < 0 && body.indexOf(terms[i]) < 0) return 0;
    }
    var value = 0;
    if (title.indexOf(query) >= 0) value += 12;
    if (body.indexOf(query) >= 0) value += 4;
    for (var j = 0; j < terms.length; j++) {
      if (title.indexOf(terms[j]) >= 0) value += 6;
      if (body.indexOf(terms[j]) >= 0) value += 2;
    }
    return value;
  }

  function render() {
    var query = input.value.trim().toLowerCase();
    results.innerHTML = "";
    if (!ready) return;
    if (!query) {
      status.textContent = "输入关键词开始搜索";
      return;
    }

    var terms = query.split(/\s+/).filter(Boolean);
    var matches = [];
    for (var i = 0; i < index.length; i++) {
      var entry = index[i];
      var url = String(entry.url || "");
      if (/\.(json|xml)$/i.test(url) || /(^|\/)search\/$/.test(url)) continue;
      var value = score(entry, query, terms);
      if (value > 0) matches.push({ entry: entry, value: value });
    }
    matches.sort(function (a, b) { return b.value - a.value; });
    matches = matches.slice(0, 12);
    status.textContent = matches.length
      ? "找到 " + matches.length + " 条结果"
      : "没有找到匹配内容";

    for (var m = 0; m < matches.length; m++) {
      var item = matches[m].entry;
      var li = document.createElement("li");
      li.className = "search__result";
      li.innerHTML =
        '<a class="search__link" href="' + escapeHtml(item.url) + '">' +
        '<span class="search__result-title">' + marked(item.title || item.url, terms) + "</span>" +
        '<span class="search__snippet">' + marked(snippet(item.content, terms), terms) + "</span>" +
        "</a>";
      results.appendChild(li);
    }
  }

  fetch("index.json", { credentials: "omit" })
    .then(function (response) {
      if (!response.ok) throw new Error("HTTP " + response.status);
      return response.json();
    })
    .then(function (data) {
      index = Array.isArray(data) ? data : [];
      ready = true;
      status.textContent = input.value.trim() ? "正在搜索…" : "输入关键词开始搜索";
      render();
    })
    .catch(function () {
      status.textContent = "索引加载失败，请刷新页面重试";
    });

  input.addEventListener("input", function () {
    if (timer !== null) window.clearTimeout(timer);
    timer = window.setTimeout(function () { timer = null; render(); }, 120);
  });
})();
