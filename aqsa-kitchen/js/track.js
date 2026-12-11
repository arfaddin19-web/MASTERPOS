/* ==========================================================================
   Aqsa Kitchen — order tracking
   --------------------------------------------------------------------------
   One endpoint, one credential: GET /api/web/orders/{code}. The code is the
   only key to the order (never an OrderId), so this page never asks for a
   phone number or an email — if you have the code, it is your order.
   ========================================================================== */
(function () {
  'use strict';

  var cfg = window.AQSA_CONFIG || {};

  function $(sel) { return document.querySelector(sel); }
  function esc(value) {
    return String(value === null || value === undefined ? '' : value)
      .replace(/[&<>"']/g, function (c) {
        switch (c) {
          case '&': return '&';
          case '<': return '<';
          case '>': return '>';
          case '"': return '"';
          default: return String.fromCharCode(39);
        }
      });
  }

  function api(path) { return (cfg.apiBase || '') + path; }

  function money(amount) {
    var n = Number(amount) || 0;
    return (cfg.currency || 'Rs') + ' ' + n.toLocaleString('en-IN', { maximumFractionDigits: 2 });
  }

  // The four fulfilment steps the panel moves an order through. Cancelled is
  // handled separately — it replaces the whole ladder.
  var STEPS = ['Received', 'Preparing', 'OutForDelivery', 'Delivered'];

  var PAYMENT_LABELS = {
    cash: 'Cash on delivery',
    fonepay: 'Fonepay',
    esewa: 'eSewa'
  };

  function showError(message) {
    var el = $('#track-error');
    el.hidden = false;
    el.textContent = message;
    $('#track-result').hidden = true;
  }

  function render(order) {
    $('#t-number').textContent = order.orderNumber;

    var badge = $('#t-fulfilment');
    badge.textContent = label(order.fulfilmentStatus);
    badge.setAttribute('data-status', order.fulfilmentStatus);

    var cancelled = order.fulfilmentStatus === 'Cancelled';
    var reached = STEPS.indexOf(order.fulfilmentStatus);
    $$('#t-steps li').forEach(function (li) {
      var index = STEPS.indexOf(li.getAttribute('data-step'));
      li.classList.remove('is-done', 'is-current');
      if (cancelled) return;                       // no ladder for a cancelled order
      if (index < reached) li.classList.add('is-done');
      if (index === reached) li.classList.add('is-current');
    });

    $('#t-payment').textContent =
      (PAYMENT_LABELS[order.paymentMethod] || order.paymentMethod) + ' · ' + label(order.paymentStatus);

    $('#t-placed').textContent = new Date(order.placedAtUtc).toLocaleString();

    var addressRow = $('#t-address-row');
    addressRow.hidden = !order.deliveryAddress;
    if (order.deliveryAddress) $('#t-address').textContent = order.deliveryAddress;

    $('#t-lines').innerHTML = (order.items || []).map(function (line) {
      return '<div class="track-line">' +
        '<span class="track-line__qty">' + line.quantity + ' ×</span>' +
        '<span class="track-line__name">' + esc(line.name) + '</span>' +
        '<span class="track-line__price">' + money(line.lineTotal) + '</span>' +
      '</div>';
    }).join('');

    var totals = '<div class="track-line"><span class="track-line__name">Items</span>' +
      '<span class="track-line__price">' + money(order.subTotal) + '</span></div>';
    if (order.deliveryFee > 0) {
      totals += '<div class="track-line"><span class="track-line__name">Delivery</span>' +
        '<span class="track-line__price">' + money(order.deliveryFee) + '</span></div>';
    }
    totals += '<div class="track-line track-line--total">' +
      '<span class="track-line__name">Total</span>' +
      '<span class="track-line__price">' + money(order.grandTotal) + '</span></div>';
    $('#t-totals').innerHTML = totals;

    $('#t-note').textContent = cancelled
      ? 'This order was cancelled. Call us if that was not expected.'
      : order.paymentStatus === 'Paid'
        ? 'Paid — thank you. We will call you when it is on its way.'
        : 'Payment is collected when your order arrives or you collect it.';

    $('#track-result').hidden = false;
  }

  function label(value) {
    if (!value) return '';
    if (value === 'OutForDelivery') return 'Out for delivery';
    return value.charAt(0).toUpperCase() + value.slice(1).toLowerCase();
  }

  function $$(selector) {
    return Array.prototype.slice.call(document.querySelectorAll(selector));
  }

  // Live updates: staff move the order along, so the page keeps looking —
  // every 15s while the order is still in flight, stopping the moment it is
  // Delivered or Cancelled (nothing left to wait for). Each refresh also runs
  // the server's payment reconciliation, so a payment made elsewhere settles
  // here too.
  var REFRESH_MS = 15000;
  var refreshTimer = null;
  var currentStatus = null;

  function isTerminal(status) {
    return status === 'Delivered' || status === 'Cancelled';
  }

  function scheduleRefresh() {
    stopRefresh();
    if (!currentStatus || isTerminal(currentStatus)) {
      var live = $('#t-live');
      if (live) live.hidden = true;
      return;
    }
    var live = $('#t-live');
    if (live) {
      live.hidden = false;
      live.textContent = 'This page updates itself every 15 seconds until your order is delivered.';
    }
    refreshTimer = setInterval(function () { fetchOrder(true); }, REFRESH_MS);
  }

  function stopRefresh() {
    if (refreshTimer) {
      clearInterval(refreshTimer);
      refreshTimer = null;
    }
  }

  function track() {
    var input = $('#track-code');
    var code = input.value.trim();
    var error = $('#track-error');

    if (!code) {
      error.hidden = false;
      error.textContent = 'Enter your tracking code.';
      $('#track-result').hidden = true;
      input.focus();
      return;
    }
    error.hidden = true;
    stopRefresh();   // a new lookup replaces the old order's refresh loop

    var button = $('#track-go');
    button.disabled = true;
    button.textContent = 'Looking…';

    fetchOrder(false).then(function () {
      button.disabled = false;
      button.textContent = 'Track my order';
    });
  }

  /** silent = a background refresh: it must never clear a view that is
   *  already showing something, or nag the customer with an error while the
   *  network blips. */
  function fetchOrder(silent) {
    var input = $('#track-code');
    var code = input.value.trim();

    return fetch(api('/api/web/orders/' + encodeURIComponent(code)), {
      headers: { 'Accept': 'application/json' }
    })
      .then(function (res) {
        return res.text().then(function (text) {
          var data = {};
          try { data = text ? JSON.parse(text) : {}; } catch (e) { /* non-JSON */ }
          if (res.status === 404) throw new Error(data.message || 'No order matches that code.');
          if (!res.ok) throw new Error('We could not look that up — please try again.');
          return data;
        });
      })
      .then(function (order) {
        render(order);
        currentStatus = order.fulfilmentStatus;
        // Keep the code in the URL so a refresh (or a shared link) still works.
        if (window.history && window.history.replaceState) {
          window.history.replaceState(null, '', '?code=' + encodeURIComponent(code));
        }
        scheduleRefresh();
      })
      .catch(function (err) {
        if (silent) return;
        showError((err && err.message) || 'We could not look that up — please try again.');
      });
  }

  function init() {
    var input = $('#track-code');
    if (!input) return;                            // not the tracking page

    $('#track-go').addEventListener('click', track);
    input.addEventListener('keydown', function (e) {
      if (e.key === 'Enter') track();
    });

    // Deep link: track.html?code=XXXX (the confirmation links here).
    var fromUrl = new URLSearchParams(window.location.search).get('code');
    if (fromUrl) {
      input.value = fromUrl.trim();
      track();
    } else {
      input.focus();
    }
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
