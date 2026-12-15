/* ==========================================================================
   Aqsa Kitchen — site behaviour
   Vanilla JS, no dependencies. Safe to load on every page.
   ========================================================================== */
(function () {
  'use strict';

  /* ---- Mobile navigation ---- */
  var toggle = document.getElementById('nav-toggle');
  var nav = document.getElementById('site-nav');

  if (toggle && nav) {
    toggle.addEventListener('click', function () {
      var open = nav.classList.toggle('is-open');
      toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
    });

    // Close the drawer when a link inside it is chosen.
    nav.addEventListener('click', function (e) {
      if (e.target.closest('a')) {
        nav.classList.remove('is-open');
        toggle.setAttribute('aria-expanded', 'false');
      }
    });
  }

  /* ---- Active nav link (matches the current file name) ---- */
  var current = (location.pathname.split('/').pop() || 'index.html');
  if (current === '') { current = 'index.html'; }

  Array.prototype.forEach.call(document.querySelectorAll('[data-nav]'), function (link) {
    if (link.getAttribute('data-nav') === current) {
      link.classList.add('is-active');
      link.setAttribute('aria-current', 'page');
    }
  });

  /* ---- Footer year ---- */
  var year = document.getElementById('year');
  if (year) { year.textContent = String(new Date().getFullYear()); }

  /* ---- Menu category filter + search (menu.html) ---- */
  var filters = document.getElementById('menu-filters');
  var list = document.getElementById('menu-list');
  var empty = document.getElementById('menu-empty');
  var search = document.getElementById('menu-search');

  // Both controls narrow the SAME card grid: a chip picks the category,
  // typing picks the dish, and they COMBINE -- a card must match the active
  // chip AND the text. Cards carry data-category and data-search (renderMenu
  // in order.js writes them). Matching the POS, where the category pills and
  // its search box filter one product grid together.
  function applyMenuFilter() {
    if (!list) { return; }
    var active = filters ? filters.querySelector('[data-filter].is-active') : null;
    var wanted = active ? active.getAttribute('data-filter') : 'all';
    var q = search ? String(search.value).trim().toLowerCase() : '';
    var shown = 0;

    Array.prototype.forEach.call(list.querySelectorAll('.menu-card'), function (card) {
      var byCat = wanted === 'all' || card.getAttribute('data-category') === wanted;
      var byText = !q || (card.getAttribute('data-search') || '').indexOf(q) !== -1;
      var match = byCat && byText;
      card.hidden = !match;
      if (match) { shown++; }
    });

    if (empty) { empty.hidden = shown > 0; }
  }

  if (filters) {
    filters.addEventListener('click', function (e) {
      var btn = e.target.closest('[data-filter]');
      if (!btn) { return; }

      Array.prototype.forEach.call(filters.querySelectorAll('[data-filter]'), function (b) {
        var on = b === btn;
        b.classList.toggle('is-active', on);
        b.setAttribute('aria-selected', on ? 'true' : 'false');
      });

      applyMenuFilter();
    });
  }

  if (search) {
    search.addEventListener('input', applyMenuFilter);
  }

  /* ---- Contact form (front-end validation only) ---- */
  var form = document.getElementById('contact-form');
  if (form) {
    var ok = document.getElementById('form-ok');

    function setError(name, show) {
      var el = form.querySelector('[data-error-for="' + name + '"]');
      if (el) { el.hidden = !show; }
    }

    form.addEventListener('submit', function (e) {
      e.preventDefault();

      var fields = ['name', 'email', 'message'];
      var valid = true;

      fields.forEach(function (name) {
        var input = form.elements[name];
        var bad = !input || !String(input.value).trim();
        setError(name, bad);
        if (bad && valid && input) { input.focus(); }
        if (bad) { valid = false; }
      });

      if (!valid) {
        if (ok) { ok.hidden = true; }
        return;
      }

      // No backend yet: show the confirmation instead of posting anywhere.
      if (ok) { ok.hidden = false; }
      form.reset();
    });

    // Clear an error as soon as the visitor starts fixing it.
    form.addEventListener('input', function (e) {
      if (e.target && e.target.name) { setError(e.target.name, false); }
    });
  }
})();
