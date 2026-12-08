(() => {
  'use strict';

  const form = document.querySelector('[data-order-form]');
  if (!form) {
    return;
  }

  const money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
  const percent = (value) => `${Number(value.toFixed(2))}%`;

  // Classic form: more rows on demand. Without script the form keeps its five rows.
  const addLine = form.querySelector('[data-add-line]');
  const lineBody = form.querySelector('[data-lines] tbody');
  if (addLine && lineBody) {
    addLine.hidden = false;
    addLine.addEventListener('click', () => {
      const rows = lineBody.querySelectorAll('[data-line]');
      if (rows.length >= 50) {
        return;
      }

      const index = rows.length;
      const clone = rows[rows.length - 1].cloneNode(true);
      clone.querySelectorAll('select, input').forEach((field) => {
        field.name = field.name.replace(/\[\d+\]/, `[${index}]`);
        field.id = field.id.replace(/\d+$/, String(index));
        field.removeAttribute('aria-invalid');
        if (field instanceof HTMLSelectElement) {
          field.selectedIndex = 0;
        } else {
          field.value = '';
        }
      });
      clone.querySelectorAll('label').forEach((label) => {
        label.htmlFor = label.htmlFor.replace(/\d+$/, String(index));
        label.textContent = label.textContent.replace(/\d+$/, String(index + 1));
      });

      lineBody.append(clone);
      clone.querySelector('select')?.focus();
    });
  }

  // Express form: price the basket on the server while the user types, with the same rules the order will use.
  const grid = form.querySelector('[data-express-grid]');
  if (!grid) {
    return;
  }

  const url = form.dataset.quoteUrl;
  const rows = [...grid.querySelectorAll('[data-grid-row]')];
  const place = form.querySelector('[data-place]');
  const status = form.querySelector('[data-quote-status]');
  const summary = form.querySelector('[data-quote-lines]');
  const taxLabel = form.querySelector('[data-tax-label]');
  const discountCells = form.querySelectorAll('[data-row="discount"]');
  const total = (name) => form.querySelector(`[data-total="${name}"]`);

  let timer = 0;
  let sequence = 0;

  const quantityOf = (row) => Number.parseInt(row.querySelector('[data-qty]').value, 10);

  const basket = () => rows
    .map((row) => ({ sku: row.dataset.sku, quantity: quantityOf(row) }))
    .filter((line) => Number.isInteger(line.quantity) && line.quantity > 0);

  const taxRegion = () => {
    const country = (form.elements.Country?.value ?? '').trim().toUpperCase();
    const state = (form.elements.State?.value ?? '').trim().toUpperCase();
    if (!country) {
      return undefined;
    }

    return state ? `${country}-${state}` : country;
  };

  const showDiscount = (visible) => discountCells.forEach((cell) => { cell.hidden = !visible; });

  const reset = () => {
    total('subtotal').textContent = money.format(0);
    total('tax').textContent = money.format(0);
    total('total').textContent = money.format(0);
    total('discount').textContent = `-${money.format(0)}`;
    showDiscount(false);
    rows.forEach((row) => { row.querySelector('[data-line-total]').textContent = '–'; });
    summary.textContent = 'No parts yet.';
    status.textContent = '';
  };

  const render = (quote) => {
    total('subtotal').textContent = money.format(quote.subtotal);
    total('discount').textContent = `-${money.format(quote.discount)}`;
    total('tax').textContent = money.format(quote.tax);
    total('total').textContent = money.format(quote.total);
    taxLabel.textContent = `Sales tax (${percent(quote.taxRate * 100)} · ${quote.taxRegion})`;
    showDiscount(quote.discount > 0);

    const byName = new Map(quote.lines.map((line) => [line.sku.toUpperCase(), line]));
    rows.forEach((row) => {
      const cell = row.querySelector('[data-line-total]');
      const line = byName.get(row.dataset.sku.toUpperCase());
      cell.textContent = line
        ? `${money.format(line.netAmount)}${line.discountPercent > 0 ? ` (−${percent(line.discountPercent)})` : ''}`
        : '–';
    });

    const units = quote.lines.reduce((sum, line) => sum + line.quantity, 0);
    summary.textContent = `${quote.lines.length} ${quote.lines.length === 1 ? 'part' : 'parts'} · ${units} units`;
    status.textContent = quote.bulkDiscountEnabled
      ? 'Bulk discount is on for you.'
      : 'Bulk discount is off for you: list prices apply.';
  };

  const problemText = async (response) => {
    try {
      const problem = await response.json();
      const first = problem.errors ? Object.values(problem.errors).flat()[0] : undefined;
      return first ?? problem.title ?? `The server answered ${response.status}.`;
    } catch {
      return `The server answered ${response.status}.`;
    }
  };

  const refresh = async () => {
    const lines = basket();
    rows.forEach((row) => row.classList.toggle('has-qty', lines.some((line) => line.sku === row.dataset.sku)));
    place.disabled = lines.length === 0;

    if (lines.length === 0) {
      sequence += 1;
      reset();
      return;
    }

    const ticket = ++sequence;
    status.textContent = 'Updating the total…';
    try {
      const response = await fetch(url, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ lines, taxRegion: taxRegion() }),
      });
      if (ticket !== sequence) {
        return;
      }

      if (response.ok) {
        render(await response.json());
      } else {
        status.textContent = await problemText(response);
      }
    } catch {
      if (ticket === sequence) {
        status.textContent = 'The live total is unavailable; the server prices the order when you place it.';
      }
    }
  };

  const schedule = () => {
    window.clearTimeout(timer);
    timer = window.setTimeout(refresh, 250);
  };

  grid.addEventListener('input', schedule);
  ['Country', 'State'].forEach((name) => form.elements[name]?.addEventListener('change', schedule));

  form.addEventListener('submit', () => {
    window.setTimeout(() => { place.disabled = true; }, 0);
  });

  refresh();
})();
