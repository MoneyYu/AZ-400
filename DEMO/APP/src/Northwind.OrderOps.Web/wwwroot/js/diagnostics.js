(() => {
  'use strict';

  const root = document.querySelector('[data-diagnostics-form]');
  if (!root) {
    return;
  }

  const form = root.querySelector('[data-simulate-form]');
  const result = root.querySelector('[data-result]');
  const resultStatus = root.querySelector('[data-result-status]');
  const resultTime = root.querySelector('[data-result-time]');
  const resultBody = root.querySelector('[data-result-body]');
  const run = root.querySelector('[data-run]');
  const burst = root.querySelector('[data-burst]');

  const payload = () => {
    const data = new FormData(form);
    const body = { fault: data.get('fault') };

    const delay = Number.parseInt(data.get('delayMs'), 10);
    if (Number.isFinite(delay)) {
      body.delayMs = delay;
    }

    const code = Number.parseInt(data.get('statusCode'), 10);
    if (Number.isFinite(code)) {
      body.statusCode = code;
    }

    const rate = Number.parseFloat(data.get('failureRate'));
    if (Number.isFinite(rate)) {
      body.failureRate = rate;
    }

    return body;
  };

  const send = async () => {
    const started = performance.now();
    try {
      const response = await fetch(root.dataset.endpoint, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify(payload()),
      });
      const text = await response.text();
      return { ok: response.ok, status: response.status, ms: Math.round(performance.now() - started), text };
    } catch (error) {
      return { ok: false, status: 0, ms: Math.round(performance.now() - started), text: String(error) };
    }
  };

  const pretty = (text) => {
    try {
      return JSON.stringify(JSON.parse(text), null, 2);
    } catch {
      return text;
    }
  };

  const show = (title, time, body) => {
    resultStatus.textContent = title;
    resultTime.textContent = time;
    resultBody.textContent = body;
    result.hidden = false;
  };

  const busy = (isBusy) => {
    run.disabled = isBusy;
    burst.disabled = isBusy;
  };

  form.addEventListener('submit', async (event) => {
    event.preventDefault();
    busy(true);
    const outcome = await send();
    show(`HTTP ${outcome.status || 'error'}`, `${outcome.ms} ms`, pretty(outcome.text));
    busy(false);
  });

  burst.addEventListener('click', async () => {
    busy(true);
    const outcomes = await Promise.all(Array.from({ length: 10 }, send));
    const failed = outcomes.filter((outcome) => !outcome.ok).length;
    const average = Math.round(outcomes.reduce((sum, outcome) => sum + outcome.ms, 0) / outcomes.length);
    const codes = [...new Set(outcomes.map((outcome) => outcome.status))].join(', ');
    show(`10 requests: ${outcomes.length - failed} ok, ${failed} failed`, `average ${average} ms`, `Status codes seen: ${codes}`);
    busy(false);
  });
})();
