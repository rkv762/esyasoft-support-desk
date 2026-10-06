// Esyasoft Support Desk – small progressive enhancements. No inline scripts (CSP: script-src 'self').
(function () {
  'use strict';

  // ---- live clock (header), format dd-MM-yyyy hh:mm:sstt in IST
  var clock = document.getElementById('clock');
  if (clock) {
    var fmt = new Intl.DateTimeFormat('en-GB', {
      timeZone: 'Asia/Kolkata', day: '2-digit', month: '2-digit', year: 'numeric',
      hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: true
    });
    var tick = function () {
      var p = {};
      fmt.formatToParts(new Date()).forEach(function (x) { p[x.type] = x.value; });
      clock.textContent = p.day + '-' + p.month + '-' + p.year + ' ' + p.hour + ':' + p.minute + ':' + p.second +
        (p.dayPeriod || '').toUpperCase();
    };
    tick();
    setInterval(tick, 1000);
  }

  // ---- mobile nav
  var toggle = document.querySelector('.nav-toggle');
  var nav = document.getElementById('topnav');
  if (toggle && nav) {
    toggle.addEventListener('click', function () {
      var open = nav.classList.toggle('open');
      toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
    });
  }

  // ---- confirm prompts (data-confirm)
  document.addEventListener('click', function (e) {
    var el = e.target.closest('[data-confirm]');
    if (el && !window.confirm(el.getAttribute('data-confirm'))) e.preventDefault();
  });

  // ---- copy to clipboard (data-copy="#selector")
  document.addEventListener('click', function (e) {
    var btn = e.target.closest('[data-copy]');
    if (!btn) return;
    var target = document.querySelector(btn.getAttribute('data-copy'));
    if (target && navigator.clipboard) {
      navigator.clipboard.writeText(target.textContent.trim()).then(function () {
        var old = btn.textContent; btn.textContent = 'Copied'; setTimeout(function () { btn.textContent = old; }, 1500);
      });
    }
  });

  // ---- dashboard tabs
  var tabs = Array.prototype.slice.call(document.querySelectorAll('.tab[data-tab]'));
  var panels = Array.prototype.slice.call(document.querySelectorAll('.tab-panel[data-panel]'));
  var tabField = document.querySelector('[data-tabfield]');
  function showTab(key) {
    tabs.forEach(function (t) {
      var on = t.getAttribute('data-tab') === key;
      t.classList.toggle('active', on);
      t.setAttribute('aria-selected', on ? 'true' : 'false');
    });
    panels.forEach(function (p) { p.hidden = p.getAttribute('data-panel') !== key; });
    if (tabField) tabField.value = key;
    try { history.replaceState(null, '', '#' + key); } catch (e) { /* ignore */ }
  }
  if (tabs.length) {
    tabs.forEach(function (t) { t.addEventListener('click', function () { showTab(t.getAttribute('data-tab')); }); });
    var hash = (location.hash || '').replace('#', '');
    if (hash && panels.some(function (p) { return p.getAttribute('data-panel') === hash; })) showTab(hash);
  }

  // ---- create ticket form
  var product = document.getElementById('productSelect');
  var module_ = document.getElementById('moduleSelect');
  if (product && module_) {
    var extraCard = document.getElementById('extraCard');
    var extraTitle = document.getElementById('extraTitle');
    var blocks = Array.prototype.slice.call(document.querySelectorAll('.xf'));

    var syncProduct = function () {
      var opt = product.options[product.selectedIndex];
      var id = product.value, code = opt ? opt.getAttribute('data-code') : '';
      Array.prototype.forEach.call(module_.options, function (o) {
        var p = o.getAttribute('data-product');
        var show = !p || p === id;
        o.hidden = !show; o.disabled = !show;
        if (!show && o.selected) module_.value = '';
      });
      var any = false;
      blocks.forEach(function (b) {
        var on = b.getAttribute('data-code') === code;
        b.hidden = !on;
        Array.prototype.forEach.call(b.querySelectorAll('input,select'), function (i) { i.disabled = !on; });
        if (on) any = true;
      });
      if (extraCard) extraCard.hidden = !any;
      if (extraTitle && opt && opt.text) extraTitle.textContent = opt.text.trim() + ' details';
    };
    product.addEventListener('change', syncProduct);
    syncProduct();

    // priority -> SLA hint
    var pri = document.getElementById('prioritySelect');
    var hint = document.getElementById('priorityHint');
    var map = {
      P1: 'First response in 30 min · resolution target 4 h',
      P2: 'First response in 2 h · resolution target 1 day',
      P3: 'First response in 4 h · resolution target 3 days',
      P4: 'First response in 1 day · resolution target 7 days'
    };
    var syncPri = function () { if (pri && hint) hint.textContent = map[pri.value] || ''; };
    if (pri) { pri.addEventListener('change', syncPri); syncPri(); }

    // duplicate suggestions
    var summary = document.getElementById('summaryInput');
    var box = document.getElementById('similarBox');
    var list = document.getElementById('similarList');
    var client = document.getElementById('clientSelect');
    var timer;
    var lookup = function () {
      if (!summary || !product.value || summary.value.length < 6) { box.hidden = true; return; }
      var url = '/Tickets/Similar?productId=' + encodeURIComponent(product.value) +
        (client && client.value ? '&clientId=' + encodeURIComponent(client.value) : '') +
        '&q=' + encodeURIComponent(summary.value);
      fetch(url, { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
        .then(function (r) { return r.ok ? r.json() : []; })
        .then(function (items) {
          list.textContent = '';
          items.forEach(function (it) {
            var li = document.createElement('li');
            var a = document.createElement('a');
            a.href = '/Tickets/Details/' + it.id; a.target = '_blank'; a.rel = 'noopener';
            a.textContent = it.number;
            li.appendChild(a);
            li.appendChild(document.createTextNode(' – ' + it.summary + ' (' + it.status + ')'));
            list.appendChild(li);
          });
          box.hidden = items.length === 0;
        })
        .catch(function () { box.hidden = true; });
    };
    if (summary) summary.addEventListener('input', function () { clearTimeout(timer); timer = setTimeout(lookup, 450); });

    // attachments list + drag & drop
    var input = document.getElementById('fileInput');
    var files = document.getElementById('fileList');
    var drop = document.getElementById('dropzone');
    var renderFiles = function () {
      files.textContent = '';
      Array.prototype.forEach.call(input.files, function (f) {
        var li = document.createElement('li');
        li.textContent = f.name + ' (' + (f.size / 1024 / 1024).toFixed(2) + ' MB)';
        files.appendChild(li);
      });
    };
    if (input) input.addEventListener('change', renderFiles);
    if (drop && input) {
      ['dragenter', 'dragover'].forEach(function (ev) { drop.addEventListener(ev, function (e) { e.preventDefault(); drop.classList.add('drag'); }); });
      ['dragleave', 'drop'].forEach(function (ev) { drop.addEventListener(ev, function (e) { e.preventDefault(); drop.classList.remove('drag'); }); });
      drop.addEventListener('drop', function (e) { if (e.dataTransfer && e.dataTransfer.files.length) { input.files = e.dataTransfer.files; renderFiles(); } });
    }
  }

  // ---- ticket details: status form reveals the fields needed for the chosen status
  var statusSelect = document.getElementById('statusSelect');
  if (statusSelect) {
    var sfs = Array.prototype.slice.call(document.querySelectorAll('.sf'));
    var label = document.getElementById('remarkLabel');
    var syncStatus = function () {
      sfs.forEach(function (s) { s.classList.toggle('show', (s.getAttribute('data-for') || '').split(' ').indexOf(statusSelect.value) >= 0); });
      var needs = ['WaitingForClient', 'OnHold', 'Rejected', 'Reopened'].indexOf(statusSelect.value) >= 0;
      if (label) label.textContent = needs ? 'Remark *' : 'Remark';
    };
    statusSelect.addEventListener('change', syncStatus);
    syncStatus();
  }

  // ---- comment form: file names + internal-note styling
  var cf = document.getElementById('commentFiles');
  var cfn = document.getElementById('commentFileNames');
  if (cf && cfn) cf.addEventListener('change', function () {
    cfn.textContent = Array.prototype.map.call(cf.files, function (f) { return f.name; }).join(', ');
  });
  var internal = document.getElementById('internalToggle');
  var submit = document.getElementById('commentSubmit');
  if (internal && submit) internal.addEventListener('change', function () {
    submit.textContent = internal.checked ? 'Post internal note' : 'Post comment';
  });
})();
