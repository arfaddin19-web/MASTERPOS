/* ==========================================================================
   Aqsa Kitchen — online ordering (cart + checkout -> MasterPOS)
   --------------------------------------------------------------------------
   Talks to the API's two public routes:
       GET  {apiBase}/api/web/menu      the published menu
       POST {api/web}/api/web/orders    place one order (cash on delivery)
   No dependencies. Uses promise chains rather than async/await so the site
   still runs on older phone WebViews.
   ========================================================================== */
(function () {
  'use strict';

  var cfg = window.AQSA_CONFIG || {};
  var CART_KEY = 'aqsakitchen.cart';
  var ORDERS_KEY = 'aqsakitchen.orders';
  var MAX_NOTE = 500;

  function $(sel, root) { return (root || document).querySelector(sel); }
  function $all(sel, root) { return Array.prototype.slice.call((root || document).querySelectorAll(sel)); }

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

  function slug(text) {
    return String(text).toLowerCase().trim()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '') || 'menu';
  }

  /** First letter of a dish — the tile behind a picture that is loading or missing. */
  function initial(name) {
    var s = String(name || '').trim();
    return s ? s.charAt(0).toUpperCase() : '•';
  }

  function money(amount) {
    var n = Number(amount) || 0;
    return (cfg.currency || 'Rs') + ' ' + n.toLocaleString('en-IN', { maximumFractionDigits: 2 });
  }

  function api(path) { return (cfg.apiBase || '') + path; }

  // ---------------------------------------------------------------- cart ---
  var cart = read(CART_KEY, []);

  function read(key, fallback) {
    try {
      var raw = window.localStorage.getItem(key);
      return raw ? JSON.parse(raw) : fallback;
    } catch (e) { return fallback; }
  }

  function write(key, value) {
    try { window.localStorage.setItem(key, JSON.stringify(value)); } catch (e) { /* private mode */ }
  }

  function saveCart() { write(CART_KEY, cart); }

  function cartCount() {
    return cart.reduce(function (sum, line) { return sum + line.quantity; }, 0);
  }

  function cartTotal() {
    return cart.reduce(function (sum, line) { return sum + line.price * line.quantity; }, 0);
  }

  function addToCart(item) {
    var existing = null;
    for (var i = 0; i < cart.length; i++) {
      if (cart[i].productId === item.productId) { existing = cart[i]; break; }
    }
    if (existing) existing.quantity += 1;
    else cart.push({ productId: item.productId, name: item.name, price: item.price, quantity: 1 });
    saveCart();
    renderCart(true);
    openCart();
  }

  function setQuantity(productId, quantity) {
    cart = cart
      .map(function (line) {
        if (line.productId !== productId) return line;
        return { productId: line.productId, name: line.name, price: line.price, quantity: quantity };
      })
      .filter(function (line) { return line.quantity > 0; });
    saveCart();
    renderCart(false);
  }

  // --------------------------------------------------------------- render ---
  var els = {};

  function renderCart(animate) {
    var count = cartCount();
    els.count.textContent = String(count);
    els.toggle.classList.toggle('has-items', count > 0);
    if (animate) {
      els.count.classList.remove('is-bump');
      // restart the animation
      void els.count.offsetWidth;
      els.count.classList.add('is-bump');
    }

    els.empty.hidden = cart.length > 0;
    els.lines.innerHTML = cart.map(function (line) {
      return '<li class="cart-line">' +
        '<div class="cart-line__body">' +
          '<span class="cart-line__name">' + esc(line.name) + '</span>' +
          '<span class="cart-line__price">' + money(line.price * line.quantity) + '</span>' +
        '</div>' +
        '<div class="qty">' +
          '<button type="button" class="qty__btn" data-qty="' + esc(line.productId) + '" data-delta="-1" aria-label="One fewer">−</button>' +
          '<span class="qty__value">' + line.quantity + '</span>' +
          '<button type="button" class="qty__btn" data-qty="' + esc(line.productId) + '" data-delta="1" aria-label="One more">+</button>' +
        '</div>' +
      '</li>';
    }).join('');

    els.total.textContent = money(cartTotal());
    els.checkout.disabled = cart.length === 0;
    renderRecent();
  }

  function renderRecent() {
    var orders = read(ORDERS_KEY, []).slice(0, 5);
    els.recent.hidden = orders.length === 0;
    els.recentList.innerHTML = orders.map(function (o) {
      return '<li><strong>' + esc(o.orderNumber) + '</strong>' +
        '<span>' + money(o.grandTotal) + '</span>' +
        '<small>' + esc(o.placedAt || '') + ' · tracking ' + esc(o.trackingCode || '') + '</small></li>';
    }).join('');
  }

  // ----------------------------------------------------------- live menu ---
  function renderMenu(items) {
    var categories = [];
    var grouped = {};
    items.forEach(function (item) {
      var cat = (item.category && String(item.category).trim()) || 'Menu';
      if (!grouped[cat]) { grouped[cat] = []; categories.push(cat); }
      grouped[cat].push(item);
    });

    els.menuList.innerHTML = categories.map(function (cat) {
      var rows = grouped[cat].map(function (item) {
        // The picture comes from the PRODUCT MASTER (Product.ImagePath) — the
        // same file the POS shows — served by /api/web/products/{id}/image.
        // The letter behind it is what shows while it loads or if it 404s.
        var thumb = item.imagePath
          ? '<div class="menu-row__thumb" data-initial="' + esc(initial(item.name)) + '">' +
              '<img src="' + esc(api('/api/web/products/' + item.id + '/image')) + '" ' +
                   'alt="" loading="lazy" onerror="this.remove()">' +
            '</div>'
          : '';
        return '<div class="menu-row' + (thumb ? ' menu-row--pic' : '') + '">' +
          thumb +
          '<div class="menu-row__body">' +
            '<h3>' + esc(item.name) + '</h3>' +
            (item.description ? '<p>' + esc(item.description) + '</p>' : '') +
          '</div>' +
          '<span class="price">' + money(item.price) + '</span>' +
          '<button type="button" class="btn-add" data-add="' + esc(item.id) + '" ' +
            'data-name="' + esc(item.name) + '" data-price="' + esc(item.price) + '">Add</button>' +
        '</div>';
      }).join('');
      return '<div class="menu-group" data-category="' + esc(slug(cat)) + '">' +
        '<h2 class="menu-group__title">' + esc(cat) + '</h2>' +
        '<div class="menu-list">' + rows + '</div>' +
      '</div>';
    }).join('');

    renderChips(categories);
  }

  // Rebuild the filter chips from the LIVE categories — or just "All" when
  // there is nothing to filter (server off, feature off, empty menu).
  // main.js listens on #menu-filters itself, so replacing its children keeps
  // the filter working.
  function renderChips(categories) {
    if (!els.filters) return;
    els.filters.innerHTML = [{ label: 'All', filter: 'all' }]
      .concat((categories || []).map(function (cat) { return { label: cat, filter: slug(cat) }; }))
      .map(function (chip, index) {
        return '<button class="chip' + (index === 0 ? ' is-active' : '') + '" type="button" ' +
          'data-filter="' + esc(chip.filter) + '" role="tab" aria-selected="' + (index === 0) + '">' +
          esc(chip.label) + '</button>';
      }).join('');
  }

  function describeError(status, data) {
    if (data && data.message) return data.message;
    if (status === 401) return 'This site is not connected to the kitchen yet — please call us.';
    if (status === 404) return 'Online ordering is switched off on the server right now.';
    if (status === 429) return 'That is a lot of orders — please wait a moment and try again.';
    if (status === 402) return 'Ordering is temporarily locked. Please call the shop.';
    if (status >= 500) return 'Something went wrong in the kitchen system — please call us to order.';
    return 'We could not place your order. Please try again.';
  }

  function loadMenu() {
    if (cfg.orderEnabled === false) {
      renderChips([]);
      els.status.hidden = false;
      els.status.textContent = 'Online ordering is off for now — please call us to order.';
      return;
    }

    fetch(api('/api/web/menu'), { headers: { 'Accept': 'application/json' } })
      .then(function (res) {
        if (res.status === 404) {
          renderChips([]);
          els.status.hidden = false;
          els.status.textContent = 'Online ordering is not switched on yet — please call us to order.';
          throw new Error('disabled');
        }
        if (!res.ok) throw new Error('menu http ' + res.status);
        return res.json();
      })
      .then(function (items) {
        if (!Array.isArray(items) || items.length === 0) {
          renderChips([]);
          els.status.hidden = false;
          els.status.textContent = 'The menu is being updated — please call us to order.';
          return;
        }
        els.status.hidden = true;
        renderMenu(items);
        document.body.classList.add('has-live-menu');
      })
      .catch(function (err) {
        if (err && err.message === 'disabled') return;
        // No sample dishes exist any more: explain, never invent a menu.
        renderChips([]);
        els.status.hidden = false;
        els.status.textContent =
          'We cannot reach the kitchen system right now — please call us to order.';
      });
  }

  // ------------------------------------------------------------ home page ---
  // Home shows the SAME live feed as the menu page (minus the basket): the
  // signature cards and the price preview both come from the product master,
  // so no dish, photo or price is ever hard-coded in the HTML.
  function loadHome() {
    var status = els.homeStatus;

    function say(message) {
      if (!status) return;
      status.hidden = false;
      status.textContent = message;
    }

    if (cfg.orderEnabled === false) {
      say('Online ordering is off for now — please call us to order.');
      return;
    }

    fetch(api('/api/web/menu'), { headers: { 'Accept': 'application/json' } })
      .then(function (res) {
        if (!res.ok) throw new Error('menu http ' + res.status);
        return res.json();
      })
      .then(function (items) {
        if (!Array.isArray(items) || items.length === 0) {
          say('The menu is being updated — please call us to order.');
          return;
        }
        renderSignature(items);
        renderPreview(items);
        if (status) status.hidden = true;
        document.body.classList.add('has-live-menu');
      })
      .catch(function () {
        say('We cannot reach the kitchen system right now — please call us to order.');
      });
  }

  // Dishes WITH a photo first (they are what makes the section look like a
  // restaurant), then whatever fills the row up to three.
  function renderSignature(items) {
    if (!els.signatureGrid) return;
    var withPhoto = items.filter(function (i) { return !!i.imagePath; });
    var withoutPhoto = items.filter(function (i) { return !i.imagePath; });
    var picks = withPhoto.concat(withoutPhoto).slice(0, 3);

    els.signatureGrid.innerHTML = picks.map(function (item) {
      return '<article class="card card--dish">' +
        '<div class="card__photo" data-initial="' + esc(initial(item.name)) + '">' +
          (item.imagePath
            ? '<img src="' + esc(api('/api/web/products/' + item.id + '/image')) + '" alt="" loading="lazy" onerror="this.remove()">'
            : '') +
        '</div>' +
        '<h3>' + esc(item.name) + '</h3>' +
        '<p>' + esc(item.description || item.category || 'Made fresh to order') + '</p>' +
        '<span class="price">' + money(item.price) + '</span>' +
      '</article>';
    }).join('');
  }

  // Four dishes in the POS's own display order (SortOrder), photos included.
  function renderPreview(items) {
    if (!els.previewList) return;
    els.previewList.innerHTML = items.slice(0, 4).map(function (item) {
      var thumb = item.imagePath
        ? '<div class="menu-row__thumb" data-initial="' + esc(initial(item.name)) + '">' +
            '<img src="' + esc(api('/api/web/products/' + item.id + '/image')) + '" alt="" loading="lazy" onerror="this.remove()">' +
          '</div>'
        : '';
      return '<div class="menu-row' + (thumb ? ' menu-row--pic' : '') + '">' +
        thumb +
        '<div class="menu-row__body">' +
          '<h3>' + esc(item.name) + '</h3>' +
          (item.description ? '<p>' + esc(item.description) + '</p>' : '') +
        '</div>' +
        '<span class="price">' + money(item.price) + '</span>' +
      '</div>';
    }).join('');
  }

  // ------------------------------------------------------------ panel UI ---
  function showView(name) {
    els.viewList.hidden = name !== 'list';
    els.viewForm.hidden = name !== 'form';
    els.viewDone.hidden = name !== 'done';
    els.title.textContent = name === 'list' ? 'Your basket'
      : name === 'form' ? 'Your details'
      : 'Order received';
  }

  function openCart() {
    els.panel.hidden = false;
    els.scrim.hidden = false;
    els.toggle.setAttribute('aria-expanded', 'true');
    document.body.classList.add('cart-open');
  }

  function closeCart() {
    els.panel.hidden = true;
    els.scrim.hidden = true;
    els.toggle.setAttribute('aria-expanded', 'false');
    document.body.classList.remove('cart-open');
  }

  function showFieldError(name, show) {
    var el = els.form.querySelector('[data-error-for="' + name + '"]');
    if (el) el.hidden = !show;
  }

  function submitOrder(ev) {
    ev.preventDefault();
    if (cart.length === 0) return;

    var name = els.form.customerName.value.trim();
    var phone = els.form.phone.value.trim();
    var fulfilment = els.form.fulfilment.value;
    var address = els.form.address.value.trim();
    var note = els.form.note.value.trim();

    var problems = [];
    if (!name) problems.push('customerName');
    if (!phone) problems.push('phone');
    if (fulfilment === 'delivery' && !address) problems.push('address');
    ['customerName', 'phone', 'address'].forEach(function (f) { showFieldError(f, problems.indexOf(f) >= 0); });
    if (problems.length) {
      els.form.querySelector('[data-error-for="' + problems[0] + '"]').scrollIntoView({ block: 'center' });
      return;
    }

    var payload = {
      siteKey: cfg.siteKey || '',
      customerName: name,
      phone: phone,
      fulfilment: fulfilment,
      address: fulfilment === 'delivery' ? address : null,
      customerNote: note.slice(0, MAX_NOTE),
      items: cart.map(function (line) {
        return { productId: line.productId, quantity: line.quantity, note: null };
      })
    };

    els.submit.disabled = true;
    els.submit.textContent = 'Sending your order…';
    els.submitError.hidden = true;

    fetch(api('/api/web/orders'), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
      body: JSON.stringify(payload)
    })
      .then(function (res) {
        return res.text().then(function (text) {
          var data = {};
          try { data = text ? JSON.parse(text) : {}; } catch (e) { /* non-JSON error body */ }
          if (res.ok) return onPlaced(data, fulfilment);
          throw new Error(describeError(res.status, data));
        });
      })
      .catch(function (err) {
        var message = (err && err.message) || '';
        var unreachable = /Failed to fetch|NetworkError|Load failed/i.test(message);
        els.submitError.hidden = false;
        els.submitError.textContent = unreachable
          ? 'We cannot reach the kitchen system — please call the shop.'
          : (message || 'We could not place your order. Please try again.');
      })
      .then(function () {
        els.submit.disabled = false;
        els.submit.textContent = 'Place order';
      });
  }

  function onPlaced(data, fulfilment) {
    var history = read(ORDERS_KEY, []);
    history.unshift({
      orderNumber: data.orderNumber,
      trackingCode: data.trackingCode,
      grandTotal: data.grandTotal,
      placedAt: new Date().toLocaleString()
    });
    write(ORDERS_KEY, history.slice(0, 10));

    els.doneNumber.textContent = data.orderNumber || '';
    els.doneTotal.textContent = money(data.grandTotal);
    els.doneTracking.textContent = data.trackingCode || '';
    els.doneWhen.textContent = fulfilment === 'delivery'
      ? 'We will call you before the rider sets off.'
      : 'We will call you when it is ready for pickup.';

    cart = [];
    saveCart();
    renderCart(false);
    showView('done');
    els.panel.scrollTop = 0;
  }

  // ---------------------------------------------------------------- init ---
  function init() {
    els = {
      toggle: $('#cart-toggle'),
      count: $('#cart-count'),
      panel: $('#cart-panel'),
      scrim: $('#cart-scrim'),
      close: $('#cart-close'),
      title: $('#cart-title'),
      viewList: $('#cart-view-list'),
      viewForm: $('#order-form'),
      viewDone: $('#cart-view-done'),
      empty: $('#cart-empty'),
      lines: $('#cart-lines'),
      total: $('#cart-total'),
      checkout: $('#go-checkout'),
      recent: $('#cart-recent'),
      recentList: $('#cart-recent-list'),
      form: $('#order-form'),
      submit: $('#place-order'),
      submitError: $('#submit-error'),
      status: $('#order-status'),
      menuList: $('#menu-list'),
      filters: $('#menu-filters'),
      doneNumber: $('#done-number'),
      doneTotal: $('#done-total'),
      doneTracking: $('#done-tracking'),
      doneWhen: $('#done-when'),
      // Home page (no basket): same live feed, minus the ordering flow.
      signatureGrid: $('#signature-grid'),
      previewList: $('#preview-list'),
      homeStatus: $('#home-status')
    };

    if (!els.toggle || !els.menuList) {
      // Not the menu page — but the home page still wants the live dishes.
      if (els.signatureGrid || els.previewList) loadHome();
      return;
    }

    els.toggle.addEventListener('click', function () {
      if (els.panel.hidden) openCart(); else closeCart();
    });
    els.close.addEventListener('click', closeCart);
    els.scrim.addEventListener('click', closeCart);
    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape' && !els.panel.hidden) closeCart();
    });

    // Add buttons (live menu) + quantity controls (basket) — both delegated.
    document.addEventListener('click', function (e) {
      var add = e.target.closest ? e.target.closest('[data-add]') : null;
      if (add) {
        addToCart({
          productId: add.getAttribute('data-add'),
          name: add.getAttribute('data-name'),
          price: Number(add.getAttribute('data-price')) || 0
        });
        return;
      }
      var qty = e.target.closest ? e.target.closest('[data-qty]') : null;
      if (qty) {
        var id = qty.getAttribute('data-qty');
        var delta = Number(qty.getAttribute('data-delta'));
        var line = cart.filter(function (l) { return l.productId === id; })[0];
        if (line) setQuantity(id, line.quantity + delta);
      }
    });

    els.checkout.addEventListener('click', function () {
      if (cart.length === 0) return;
      showView('form');
      els.form.customerName.focus();
    });
    els.form.addEventListener('submit', submitOrder);
    $all('[data-back]').forEach(function (btn) {
      btn.addEventListener('click', function () { showView('list'); });
    });

    // Delivery shows the address box only when it is needed.
    $all('input[name="fulfilment"]').forEach(function (radio) {
      radio.addEventListener('change', function () {
        var delivery = els.form.fulfilment.value === 'delivery';
        var addressRow = $('#address-row', els.form);
        addressRow.hidden = !delivery;
        if (delivery) els.form.address.focus();
      });
    });

    showView('list');
    renderCart(false);
    loadMenu();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
