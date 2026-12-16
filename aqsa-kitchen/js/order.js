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
  // An order that was PLACED but whose online payment never completed. Kept
  // so the shopper can come back and finish paying instead of finding an
  // empty basket -- reported as "all my order went blank" while the POS
  // already had the order. Cleared on success, on cash, and on Start over.
  var PENDING_KEY = 'aqsakitchen.pendingPayment';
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

  /** The figure alone, WITHOUT the currency symbol. The checkout shows the
   *  symbol once, on the Total -- repeating it down a rate/amount column is
   *  noise. Anything that is a total keeps money(). */
  function figure(amount) {
    var n = Number(amount) || 0;
    return n.toLocaleString('en-IN', { maximumFractionDigits: 2 });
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
    // Deliberately does NOT open the drawer. Covering the menu after every
    // tap is what made adding one dish block the next: renderCart() shows the
    // small summary bar instead, and the drawer opens only when asked for.
    renderCart(true);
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

    // The non-blocking summary: the SAME numbers as the drawer, none of its
    // overlay. This is the only thing an add reveals -- the drawer opens when
    // the shopper asks for it (header toggle, the summary itself, or Checkout).
    if (els.peek) {
      els.peekCount.textContent = String(count);
      els.peekTotal.textContent = money(cartTotal());
      els.peek.hidden = cart.length === 0;
    }

    renderRecent();

    // The basket changed, so the counts on the tiles changed with it.
    syncMenuQty();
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
  // The tiles carry their own pick-count in the top-right corner, so a
  // shopper can see how many of each dish they have chosen without opening
  // the basket. The menu is rendered ONCE and then filtered in place, so the
  // badges are updated in place too -- re-rendering the whole grid on every
  // tap would reload every photo and throw away the active search/filter.
  function syncMenuQty() {
    if (!els.menuList) return;

    var counts = {};
    for (var i = 0; i < cart.length; i++) counts[cart[i].productId] = cart[i].quantity;

    var badges = els.menuList.querySelectorAll('[data-qty-for]');
    for (var j = 0; j < badges.length; j++) {
      var n = counts[badges[j].getAttribute('data-qty-for')] || 0;
      badges[j].textContent = n > 0 ? String(n) : '';
      badges[j].hidden = n <= 0;
    }
  }

  function renderMenu(items) {
    var categories = [];
    items.forEach(function (item) {
      var cat = (item.category && String(item.category).trim()) || 'Menu';
      if (categories.indexOf(cat) === -1) { categories.push(cat); }
    });

    // One FLAT grid of cards, arranged the way the POS arranges its products
    // -- photo, name, price, Add -- instead of a heading per category. The
    // category now travels on the card (data-category) and the searchable
    // text on data-search, so the chips and the search box narrow the SAME
    // list (applyMenuFilter in main.js).
    // .menu-row is deliberately untouched: the home page's preview still
    // renders it.
    els.menuList.innerHTML = items.map(function (item) {
      var cat = (item.category && String(item.category).trim()) || 'Menu';
      // The picture comes from the PRODUCT MASTER (Product.ImagePath) -- the
      // same file the POS shows -- served by /api/web/products/{id}/image.
      // The letter behind it is what shows while it loads or if it 404s, so a
      // dish with no photo still occupies the same tile instead of collapsing
      // the card to a different height.
      var thumb = '<div class="menu-card__thumb" data-initial="' + esc(initial(item.name)) + '">' +
        (item.imagePath
          ? '<img src="' + esc(api('/api/web/products/' + item.id + '/image')) + '" ' +
                 'alt="" loading="lazy" onerror="this.remove()">'
          : '') +
        // How many of this dish are already in the basket, shown on the tile
        // itself so the shopper sees their picks without opening the basket.
        // Filled in by syncMenuQty(); hidden until the count is at least one.
        '<span class="menu-card__qty" data-qty-for="' + esc(item.id) + '" hidden></span>' +
      '</div>';
      // The server decides availability with the POS's own stock rules, so an
      // out-of-stock dish loses its Add button instead of failing later.
      var available = item.available !== false;
      var action = available
        ? '<button type="button" class="btn-add" data-add="' + esc(item.id) + '" ' +
            'data-name="' + esc(item.name) + '" data-price="' + esc(item.price) + '">Add</button>'
        : '<span class="soldout">Sold out</span>';
      return '<article class="menu-card' + (available ? '' : ' is-soldout') + '" ' +
             'data-category="' + esc(slug(cat)) + '" ' +
             'data-search="' + esc(String(item.name).toLowerCase()) + '">' +
        thumb +
        '<div class="menu-card__body">' +
          '<h3>' + esc(item.name) + '</h3>' +
          (item.description ? '<p>' + esc(item.description) + '</p>' : '') +
        '</div>' +
        '<div class="menu-card__foot">' +
          '<span class="price">' + money(item.price) + '</span>' +
          action +
        '</div>' +
      '</article>';
    }).join('');

    renderChips(categories);
    // The grid was just rebuilt from scratch, so the badges start empty and
    // take the counts from whatever is already in the basket.
    syncMenuQty();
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
  // restaurant), then whatever fills the row up to three — available items
  // only, so the home page never advertises something that cannot be ordered.
  function renderSignature(items) {
    if (!els.signatureGrid) return;
    var live = items.filter(function (i) { return i.available !== false; });
    var soldOut = items.filter(function (i) { return i.available === false; });
    var withPhoto = live.filter(function (i) { return !!i.imagePath; });
    var withoutPhoto = live.filter(function (i) { return !i.imagePath; });
    var picks = withPhoto.concat(withoutPhoto).slice(0, 3);
    if (picks.length < 3) picks = picks.concat(soldOut.slice(0, 3 - picks.length));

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

  // Four dishes in the POS's own display order (SortOrder), photos included —
  // available ones first, so the preview never advertises a sold-out dish.
  function renderPreview(items) {
    if (!els.previewList) return;
    var live = items.filter(function (i) { return i.available !== false; });
    var picks = live.concat(items.filter(function (i) { return i.available === false; })).slice(0, 4);
    els.previewList.innerHTML = picks.map(function (item) {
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
    var checkout = name === 'form' || name === 'pay' || name === 'done';

    els.viewList.hidden = name !== 'list';
    els.viewForm.hidden = name !== 'form';
    els.viewPay.hidden = name !== 'pay';
    els.viewDone.hidden = name !== 'done';

    // Swap SURFACES, not just contents: the basket stays in the side drawer
    // and every checkout step opens the popup. Going back to the basket closes
    // the popup; it does not reopen the drawer by itself (Back to basket and
    // the header toggle do that explicitly, so closing checkout never leaves
    // an empty drawer in the shopper's face).
    if (checkout) {
      closeCart();
      openCheckout();
      els.title.textContent = name === 'form' ? 'Your details'
        : name === 'pay' ? 'Pay now'
        : 'Order received';
    } else {
      closeCheckout();
    }

    // Recompute the item list and totals EVERY time the details view opens.
    // It used to run only when the fulfilment radio changed, so a basket
    // grown after that showed a stale figure -- reported as "5 items Rs 620
    // in the bar but Rs 280 at checkout".
    if (name === 'form') { updateSummary(); }
    if (name !== 'pay') stopPaymentPolling();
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

  // Checkout is a POPUP, not a second view in the drawer: the basket and the
  // payment flow are separate surfaces, so reviewing the order never means
  // losing sight of the menu, and paying happens in one focused place.
  function openCheckout() {
    els.checkoutScrim.hidden = false;
    els.checkoutModal.hidden = false;
    document.body.classList.add('checkout-open');
  }

  function closeCheckout() {
    els.checkoutScrim.hidden = true;
    els.checkoutModal.hidden = true;
    document.body.classList.remove('checkout-open');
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
    var isDelivery = fulfilment === 'delivery';
    var zoneId = isDelivery ? els.areaSelect.value : '';
    var method = selectedPaymentMethod();

    var problems = [];
    if (!name) problems.push('customerName');
    if (!phone) problems.push('phone');
    if (isDelivery && !address) problems.push('address');
    if (isDelivery && !zoneId) problems.push('area');
    ['customerName', 'phone', 'address', 'area'].forEach(function (f) { showFieldError(f, problems.indexOf(f) >= 0); });
    if (problems.length) {
      els.form.querySelector('[data-error-for="' + problems[0] + '"]').scrollIntoView({ block: 'center' });
      return;
    }

    // The area's minimum: say it here as well as in the summary, so the
    // customer never submits a basket the server will only refuse.
    if (underMinimum()) {
      if (els.minOrderNote) {
        els.minOrderNote.hidden = false;
        els.minOrderNote.scrollIntoView({ block: 'center' });
      }
      return;
    }

    var payload = {
      siteKey: cfg.siteKey || '',
      customerName: name,
      phone: phone,
      fulfilment: fulfilment,
      address: isDelivery ? address : null,
      customerNote: note.slice(0, MAX_NOTE),
      // The server prices delivery from the AREA (never from us) and rejects
      // an unconfigured payment method, so this is a choice, not a quote.
      paymentMethod: method,
      deliveryZoneId: isDelivery && zoneId ? zoneId : null,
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
          if (res.ok) {
            // Cash → straight to the confirmation. Fonepay/eSewa → the order
            // EXISTS but is not settled, so the customer pays next.
            if (data.paymentRequired) return onPaymentRequired(data);
            return onPlaced(data, fulfilment);
          }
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

  function recordOrder(data) {
    var history = read(ORDERS_KEY, []);
    history.unshift({
      orderNumber: data.orderNumber,
      trackingCode: data.trackingCode,
      grandTotal: data.grandTotal,
      placedAt: new Date().toLocaleString()
    });
    write(ORDERS_KEY, history.slice(0, 10));
  }

  // The ORDER is placed the moment the server accepts it, so the basket
  // clears then — not when the money arrives. Keeping it full after an
  // abandoned payment would invite a duplicate order for the same food.
  function clearBasket() {
    cart = [];
    saveCart();
    renderCart(false);
  }

  function showConfirmation(data, fulfilment, paidNote) {
    els.doneNumber.textContent = data.orderNumber || '';
    els.doneTotal.textContent = money(data.grandTotal);
    els.doneTracking.textContent = data.trackingCode || '';
    els.doneWhen.textContent = paidNote || (fulfilment === 'delivery'
      ? 'We will call you before the rider sets off.'
      : 'We will call you when it is ready for pickup.');

    // Deep link straight into the tracker with this order's code.
    var trackLink = document.getElementById('done-track');
    if (trackLink && data.trackingCode) {
      trackLink.href = 'track.html?code=' + encodeURIComponent(data.trackingCode);
    }

    showView('done');
    els.panel.scrollTop = 0;
  }

  function onPlaced(data, fulfilment) {
    recordOrder(data);
    // Cash never leaves a marker of its own; clearing here also covers a
    // shopper who abandoned an online payment and then re-placed as cash.
    write(PENDING_KEY, null);
    clearBasket();
    showConfirmation(data, fulfilment);
  }

  // ------------------------------------------------------- checkout options ---
  // Payment methods and delivery areas come from the SERVER (the shop's own
  // panel), so the checkout can never offer something the shop has not set up.
  var checkout = { zones: [], methods: [] };

  function loadCheckoutOptions() {
    fetch(api('/api/web/checkout-options'), { headers: { 'Accept': 'application/json' } })
      .then(function (res) {
        if (!res.ok) return null;
        return res.json();
      })
      .then(function (options) {
        if (!options) return;
        checkout.zones = options.deliveryZones || [];
        checkout.methods = (options.paymentMethods || []).filter(function (m) { return m.enabled; });
        renderAreas();
        renderPaymentMethods(checkout.methods);
        syncFulfilment();
      })
      .catch(function () { /* no options: cash + pickup still work */ });
  }

  function renderAreas() {
    if (!els.areaSelect) return;
    els.areaSelect.innerHTML = checkout.zones.map(function (z) {
      var label = z.name + ' — ' + money(z.fee) + (z.minOrder ? ' (min ' + money(z.minOrder) + ')' : '');
      return '<option value="' + esc(z.id) + '">' + esc(label) + '</option>';
    }).join('');

    // No areas configured → delivery simply is not offered.
    var deliveryRadio = els.form.querySelector('input[name="fulfilment"][value="delivery"]');
    if (deliveryRadio) {
      deliveryRadio.disabled = checkout.zones.length === 0;
      if (checkout.zones.length === 0 && deliveryRadio.checked) {
        var pickup = els.form.querySelector('input[name="fulfilment"][value="pickup"]');
        if (pickup) pickup.checked = true;
      }
    }
  }

  function renderPaymentMethods(methods) {
    if (!els.paymentMethods) return;
    var list = methods.length ? methods : [{ code: 'cash', label: 'Cash on delivery', hint: 'Pay when your order arrives.' }];
    els.paymentMethods.innerHTML = list.map(function (m, i) {
      // Compact and side by side (see #payment-methods in the stylesheet).
      // The hint moves to the title attribute: dropping the second line is
      // what lets each option shrink from a full-width card to a pill that
      // shares its row with the others.
      return '<label class="choice" title="' + esc(m.hint || '') + '">' +
        '<input type="radio" name="payment" value="' + esc(m.code) + '"' + (i === 0 ? ' checked' : '') + '>' +
        '<span class="choice__text"><strong>' + esc(m.label) + '</strong></span>' +
      '</label>';
    }).join('');
    $all('input[name="payment"]', els.form).forEach(function (radio) {
      radio.addEventListener('change', updateSummary);
    });
  }

  function selectedPaymentMethod() {
    var checked = els.form.querySelector('input[name="payment"]:checked');
    return checked ? checked.value : 'cash';
  }

  function selectedZone() {
    if (!els.areaSelect || !els.areaSelect.value) return null;
    return checkout.zones.filter(function (z) { return z.id === els.areaSelect.value; })[0] || null;
  }

  function syncFulfilment() {
    var delivery = els.form.fulfilment.value === 'delivery';
    if (els.addressRow) els.addressRow.hidden = !delivery;
    if (els.areaRow) els.areaRow.hidden = !delivery;
    if (delivery && els.areaSelect && !els.areaSelect.value && checkout.zones.length) {
      els.areaSelect.value = checkout.zones[0].id;
    }
    updateSummary();
  }

  function updateSummary() {
    if (!els.summary) return;
    var subtotal = cart.reduce(function (sum, line) { return sum + line.price * line.quantity; }, 0);
    var zone = els.form.fulfilment.value === 'delivery' ? selectedZone() : null;
    var fee = zone ? zone.fee : 0;
    els.sumItems.textContent = figure(subtotal);
    els.sumFeeRow.hidden = !zone;
    els.sumFee.textContent = figure(fee);
    // The Total is the one place on this screen that keeps the symbol.
    els.sumTotal.textContent = money(subtotal + fee);
    els.summary.hidden = false;

    // The basket as a list -- dish, quantity, rate, line amount -- so the
    // shopper can re-check every line here instead of backing out to the
    // drawer. Built from the SAME cart the drawer edits, so the list and the
    // totals above it can never disagree.
    if (els.review) {
      els.review.innerHTML =
        '<thead><tr><th>Item</th><th class="num">Qty</th><th class="num">Rate</th><th class="num">Amount</th></tr></thead>' +
        '<tbody>' + cart.map(function (line) {
          return '<tr>' +
            '<td>' + esc(line.name) + '</td>' +
            '<td class="num">' + line.quantity + '</td>' +
            '<td class="num">' + figure(line.price) + '</td>' +
            '<td class="num">' + figure(line.price * line.quantity) + '</td>' +
          '</tr>';
        }).join('') + '</tbody>';
    }

    // Say it BEFORE the server rejects it: each area can carry a minimum,
    // and a customer who only learns at submit time has wasted a form.
    if (els.minOrderNote) {
      if (zone && zone.minOrder && subtotal < zone.minOrder) {
        els.minOrderNote.hidden = false;
        els.minOrderNote.textContent =
          'The ' + zone.name + ' area needs a minimum order of ' + money(zone.minOrder) +
          ' — add ' + money(zone.minOrder - subtotal) + ' more to check out.';
      } else {
        els.minOrderNote.hidden = true;
      }
    }
  }

  /** Under-minimum baskets are refused server-side too; this just says it first. */
  function underMinimum() {
    if (els.form.fulfilment.value !== 'delivery') return false;
    var zone = selectedZone();
    if (!zone || !zone.minOrder) return false;
    var subtotal = cart.reduce(function (sum, line) { return sum + line.price * line.quantity; }, 0);
    return subtotal < zone.minOrder;
  }

  // ---------------------------------------------------------- online payment ---
  var payment = { code: null, order: null, method: null, reference: null, correlationId: null, timer: null, polls: 0 };

  function onPaymentRequired(data) {
    recordOrder(data);
    // Deliberately does NOT clear the basket. It used to, and closing the QR
    // page then blanked the shopper's order while the order itself was
    // already on the server -- reported as "all my order went blank" even
    // though POS had it. The order is hidden from the POS until it is paid
    // (OrderService.ListOpenAsync), so keeping the basket cannot make
    // anything get prepared twice; it survives so the shopper can finish
    // paying, or start over and pay cash instead.
    write(PENDING_KEY, {
      code: data.trackingCode,
      trackingCode: data.trackingCode,
      method: data.paymentMethod,
      orderNumber: data.orderNumber,
      grandTotal: data.grandTotal,
      orderType: data.orderType,
      placedAt: new Date().toISOString()
    });
    payment.code = data.trackingCode;
    payment.order = data;
    payment.method = data.paymentMethod;

    els.payCode.textContent = data.trackingCode;
    els.payAmount.textContent = money(data.grandTotal) + ' · ' + (data.orderNumber || '');
    els.payStatus.textContent = 'Getting a payment code…';
    els.payRetry.hidden = true;
    els.payLink.hidden = true;
    els.payCheck.disabled = false;
    showView('pay');
    startPayment();
  }

  // A payment that was STARTED and never finished: say so on the menu page and
  // offer the only two things a shopper can do about it -- finish paying, or
  // start over. Start over keeps the basket (the reported complaint was an
  // emptied one) and drops only the marker; the abandoned order stays hidden
  // from the POS until StaleOpenOrderCleanupService sweeps it.
  function initPendingPayment() {
    var pending = read(PENDING_KEY, null);
    if (!pending || !pending.code || !els.payResume) return;

    els.payResume.hidden = false;
    if (els.payResumeNumber) els.payResumeNumber.textContent = pending.orderNumber || '';
    if (els.payResumeTotal) els.payResumeTotal.textContent = money(pending.grandTotal || 0);

    if (els.payResumeGo) {
      els.payResumeGo.addEventListener('click', function () {
        payment.code = pending.code;
        payment.method = pending.method;
        payment.order = pending;
        if (els.payCode) els.payCode.textContent = pending.code || '';
        if (els.payAmount) els.payAmount.textContent = money(pending.grandTotal || 0) + ' - ' + (pending.orderNumber || '');
        if (els.payStatus) els.payStatus.textContent = 'Waiting for payment...';
        els.payResume.hidden = true;
        showView('pay');
        startPayment();
      });
    }

    if (els.payResumeDiscard) {
      els.payResumeDiscard.addEventListener('click', function () {
        write(PENDING_KEY, null);
        els.payResume.hidden = true;
      });
    }
  }

  function startPayment() {
    els.payStatus.textContent = 'Getting a payment code…';
    els.payRetry.hidden = true;

    fetch(api('/api/web/orders/' + payment.code + '/payment'), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
      body: JSON.stringify({ siteKey: cfg.siteKey || '', method: payment.method })
    })
      .then(function (res) {
        return res.text().then(function (text) {
          var data = {};
          try { data = text ? JSON.parse(text) : {}; } catch (e) { /* non-JSON */ }
          if (!res.ok) throw new Error(describeError(res.status, data));

          payment.reference = data.reference;
          payment.correlationId = data.correlationId;
          els.payQr.src = api(data.qrImageUrl);
          els.payQrBox.hidden = false;

          if (data.paymentUrl) {
            els.payLink.href = data.paymentUrl;
            els.payLink.hidden = false;
            els.payLink.textContent = 'Open ' + (payment.method === 'esewa' ? 'eSewa' : 'Fonepay') + ' to pay';
          }
          els.payStatus.textContent = payment.method === 'esewa'
            ? 'Scan the code, or open eSewa on this device.'
            : 'Scan with the Fonepay app and approve the payment.';
          payment.polls = 0;
          schedulePoll();
        });
      })
      .catch(function (err) {
        els.payStatus.textContent = (err && err.message) || 'Could not start the payment — please try again.';
        els.payRetry.hidden = false;
      });
  }

  function schedulePoll() {
    stopPaymentPolling();
    payment.timer = setInterval(checkPayment, 5000);
    checkPayment();
  }

  function stopPaymentPolling() {
    if (payment.timer) {
      clearInterval(payment.timer);
      payment.timer = null;
    }
  }

  function checkPayment() {
    if (!payment.code || !payment.reference) return;

    payment.polls += 1;
    if (payment.polls > 60) {                 // ~5 minutes of waiting
      stopPaymentPolling();
      els.payStatus.textContent =
        'Still waiting for the payment. Your order is reserved — keep the tracking code to check later.';
      els.payRetry.hidden = false;
      return;
    }

    fetch(api('/api/web/orders/' + payment.code + '/payment/status'), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
      body: JSON.stringify({
        siteKey: cfg.siteKey || '',
        reference: payment.reference,
        correlationId: payment.correlationId
      })
    })
      .then(function (res) {
        return res.text().then(function (text) {
          var data = {};
          try { data = text ? JSON.parse(text) : {}; } catch (e) { /* non-JSON */ }
          return { ok: res.ok, status: res.status, data: data };
        });
      })
      .then(function (r) {
        if (!r.ok) {
          els.payStatus.textContent = describeError(r.status, r.data);
          return;
        }
        if (r.data.paid) {
          stopPaymentPolling();
          // Paid -- the pending marker has served its purpose, and the order
          // now joins the POS open list like any other bill.
          write(PENDING_KEY, null);
          showConfirmation(payment.order, payment.order && payment.order.orderType === 'Delivery' ? 'delivery' : 'pickup',
            'Paid online — ' + (payment.method === 'esewa' ? 'eSewa' : 'Fonepay') + '. We are starting on it now.');
          return;
        }
        if (r.data.failed) {
          stopPaymentPolling();
          els.payStatus.textContent = 'That payment did not go through' +
            (r.data.detail ? ' (' + r.data.detail + ')' : '') + '. You can try again.';
          els.payRetry.hidden = false;
          els.payCheck.disabled = false;
          return;
        }
        els.payStatus.textContent = 'Waiting for payment… (' + (r.data.state || 'pending') + ')';
      })
      .catch(function () { /* transient network error — keep polling */ });
  }

  // ---------------------------------------------------------------- init ---
  function init() {
    els = {
      toggle: $('#cart-toggle'),
      count: $('#cart-count'),
      panel: $('#cart-panel'),
      scrim: $('#cart-scrim'),
      close: $('#cart-close'),
      // The popup's title, not the drawer's -- the drawer's heading is the
      // static "Your basket" now that checkout lives elsewhere.
      title: $('#checkout-title'),
      checkoutModal: $('#checkout-modal'),
      checkoutScrim: $('#checkout-scrim'),
      checkoutClose: $('#checkout-close'),
      viewList: $('#cart-view-list'),
      viewForm: $('#order-form'),
      viewDone: $('#cart-view-done'),
      empty: $('#cart-empty'),
      lines: $('#cart-lines'),
      total: $('#cart-total'),
      checkout: $('#go-checkout'),
      peek: $('#cart-peek'),
      peekCount: $('#cart-peek-count'),
      peekTotal: $('#cart-peek-total'),
      peekOpen: $('#cart-peek-open'),
      peekCheckout: $('#cart-peek-checkout'),
      payResume: $('#pay-resume'),
      payResumeNumber: $('#pay-resume-number'),
      payResumeTotal: $('#pay-resume-total'),
      payResumeGo: $('#pay-resume-go'),
      payResumeDiscard: $('#pay-resume-discard'),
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
      // checkout: delivery areas, payment choice, order summary, pay step
      addressRow: $('#address-row'),
      areaRow: $('#area-row'),
      areaSelect: $('#order-area'),
      paymentMethods: $('#payment-methods'),
      summary: $('#order-summary'),
      review: $('#order-review'),
      sumItems: $('#sum-items'),
      sumFeeRow: $('#sum-fee-row'),
      sumFee: $('#sum-fee'),
      sumTotal: $('#sum-total'),
      minOrderNote: $('#min-order-note'),
      viewPay: $('#cart-view-pay'),
      payAmount: $('#pay-amount'),
      payQrBox: $('#pay-qr-box'),
      payQr: $('#pay-qr'),
      payLink: $('#pay-link'),
      payStatus: $('#pay-status'),
      payCheck: $('#pay-check'),
      payRetry: $('#pay-retry'),
      payCode: $('#pay-code'),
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
    els.checkoutClose.addEventListener('click', closeCheckout);
    els.checkoutScrim.addEventListener('click', closeCheckout);
    document.addEventListener('keydown', function (e) {
      if (e.key !== 'Escape') return;
      // Close whichever surface is up; checkout sits above the drawer, so it
      // goes first rather than both closing at once.
      if (!els.checkoutModal.hidden) { closeCheckout(); return; }
      if (!els.panel.hidden) closeCart();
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

    // The summary bar's two actions. Both OPEN the drawer, because the
    // details form and the payment step live inside it -- but only when the
    // shopper asks, never as a side effect of adding a dish.
    if (els.peekOpen) {
      els.peekOpen.addEventListener('click', function () { openCart(); });
    }
    if (els.peekCheckout) {
      els.peekCheckout.addEventListener('click', function () {
        if (cart.length === 0) return;
        // showView('form') opens the checkout popup and closes the drawer, so
        // there is nothing to open here first.
        showView('form');
        els.form.customerName.focus();
      });
    }

    els.form.addEventListener('submit', submitOrder);
    // Back out of checkout: "Back to basket" reopens the drawer, "Back to the
    // menu" only closes the popup -- the basket survives either way, so the
    // empty drawer is never flashed at someone who just ordered.
    $all('[data-back-basket]').forEach(function (btn) {
      btn.addEventListener('click', function () { showView('list'); openCart(); });
    });
    $all('[data-back-menu]').forEach(function (btn) {
      btn.addEventListener('click', function () { showView('list'); });
    });

    // Delivery shows the address AND the shop's delivery areas (with their
    // charges); pickup shows neither. Everything here reads the options the
    // server returned — see loadCheckoutOptions().
    $all('input[name="fulfilment"]').forEach(function (radio) {
      radio.addEventListener('change', syncFulfilment);
    });
    if (els.areaSelect) els.areaSelect.addEventListener('change', updateSummary);

    // Online payment step.
    if (els.payCheck) els.payCheck.addEventListener('click', checkPayment);
    if (els.payRetry) els.payRetry.addEventListener('click', startPayment);

    showView('list');
    renderCart(false);
    loadCheckoutOptions();
    loadMenu();
    // Only reached on the menu page (the guard above returns early elsewhere).
    initPendingPayment();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', init);
  } else {
    init();
  }
})();
