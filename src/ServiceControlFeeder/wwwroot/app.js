"use strict";

const $ = (id) => document.getElementById(id);

let running = false;
let endpointCards = new Map();   // name -> { el, inputs }
let floodEndpointsKnown = "";

// ---- chart ----
const chartData = {
  labels: Array(60).fill(""),
  datasets: [
    { label: "Processed/s", data: Array(60).fill(0), borderColor: "#3fb950", backgroundColor: "rgba(63,185,80,.15)", fill: true, tension: .3, pointRadius: 0, borderWidth: 2 },
    { label: "Failed/s", data: Array(60).fill(0), borderColor: "#f85149", backgroundColor: "rgba(248,81,73,.15)", fill: true, tension: .3, pointRadius: 0, borderWidth: 2 }
  ]
};
const chart = new Chart($("chart"), {
  type: "line",
  data: chartData,
  options: {
    animation: false,
    responsive: true,
    maintainAspectRatio: false,
    scales: {
      x: { display: false },
      y: { beginAtZero: true, grid: { color: "#2a3441" }, ticks: { color: "#8b98a9" } }
    },
    plugins: { legend: { labels: { color: "#8b98a9", boxWidth: 12 } } }
  }
});

function pushChart(processed, failed) {
  chartData.datasets[0].data.push(processed);
  chartData.datasets[0].data.shift();
  chartData.datasets[1].data.push(failed);
  chartData.datasets[1].data.shift();
  chart.update();
}

// ---- api helpers ----
async function post(url, body) {
  const res = await fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body)
  });
  if (!res.ok) {
    const txt = await res.text();
    console.error("POST " + url + " failed", txt);
  }
  return res;
}

// ---- run toggle ----
$("runToggle").addEventListener("click", async () => {
  await post("/api/state/running", { running: !running });
});

function setRunning(value) {
  running = value;
  const btn = $("runToggle");
  btn.textContent = value ? "Stop feed" : "Start feed";
  btn.classList.toggle("running", value);
  btn.classList.toggle("stopped", !value);
}

// ---- endpoint cards ----
function buildEndpointCard(ep) {
  const el = document.createElement("div");
  el.className = "endpoint";
  el.innerHTML = `
    <div class="endpoint-head">
      <span><span class="name"></span> <span class="role-badge"></span></span>
      <label class="switch"><input type="checkbox" data-k="enabled"><span class="slider-toggle"></span></label>
    </div>
    <div class="endpoint-counters">
      <span class="c-ok">▲ <span data-c="processed">0</span></span>
      <span class="c-bad">✖ <span data-c="failed">0</span></span>
      <span>Σ <span data-c="sent">0</span> sent</span>
    </div>
    ${rangeRow("Messages / sec", "messagesPerSecond", 0, 100, 0.5)}
    ${dualRangeRow("Processing time (ms)", "processingTime", "processingTimeMinMs", "processingTimeMaxMs", 0, 2000, 10)}
    ${dualRangeRow("Critical time (ms)", "criticalTime", "criticalTimeMinMs", "criticalTimeMaxMs", 0, 5000, 50)}
    ${rangeRow("Error rate (%)", "errorRatePercent", 0, 100, 0.5)}
  `;

  const inputs = {};
  el.querySelectorAll("input[type=range]:not([data-pair])").forEach((input) => {
    const key = input.dataset.k;
    inputs[key] = input;
    input.addEventListener("input", () => updateValLabel(input));
    input.addEventListener("change", () => {
      const payload = {};
      payload[key] = parseFloat(input.value);
      post(`/api/endpoints/${encodeURIComponent(ep.name)}`, payload);
    });
  });

  el.querySelectorAll(".dual-range").forEach((wrap) => {
    const [minInput, maxInput] = wrap.querySelectorAll("input[type=range]");
    inputs[minInput.dataset.k] = minInput;
    inputs[maxInput.dataset.k] = maxInput;

    const sync = (moved) => {
      // Thumbs may not cross: the moved one is clamped against the other.
      let lo = parseFloat(minInput.value), hi = parseFloat(maxInput.value);
      if (lo > hi) {
        if (moved === minInput) { minInput.value = hi; lo = hi; }
        else { maxInput.value = lo; hi = lo; }
      }
      updatePairVisuals(wrap);
    };

    [minInput, maxInput].forEach((input) => {
      input.addEventListener("input", () => sync(input));
      input.addEventListener("change", () => {
        sync(input);
        const payload = {};
        payload[minInput.dataset.k] = parseFloat(minInput.value);
        payload[maxInput.dataset.k] = parseFloat(maxInput.value);
        post(`/api/endpoints/${encodeURIComponent(ep.name)}`, payload);
      });
    });
  });

  const enabled = el.querySelector('input[data-k="enabled"]');
  inputs.enabled = enabled;
  enabled.addEventListener("change", () => {
    post(`/api/endpoints/${encodeURIComponent(ep.name)}`, { enabled: enabled.checked });
  });

  $("endpoints").appendChild(el);
  return { el, inputs };
}

function rangeRow(label, key, min, max, step) {
  return `
    <div class="control">
      <label>${label} <span class="val" data-val="${key}"></span></label>
      <input type="range" data-k="${key}" min="${min}" max="${max}" step="${step}">
    </div>`;
}

function dualRangeRow(label, pair, minKey, maxKey, min, max, step) {
  return `
    <div class="control">
      <label>${label} <span class="val" data-val="${pair}"></span></label>
      <div class="dual-range" data-pair="${pair}">
        <div class="dr-track"></div>
        <div class="dr-fill"></div>
        <input type="range" data-k="${minKey}" data-pair="${pair}" min="${min}" max="${max}" step="${step}">
        <input type="range" data-k="${maxKey}" data-pair="${pair}" min="${min}" max="${max}" step="${step}">
      </div>
    </div>`;
}

function updateValLabel(input) {
  const card = input.closest(".endpoint");
  const label = card.querySelector(`[data-val="${input.dataset.k}"]`);
  if (label) label.textContent = input.value;
}

function updatePairVisuals(wrap) {
  const [minInput, maxInput] = wrap.querySelectorAll("input[type=range]");
  const lo = parseFloat(minInput.value), hi = parseFloat(maxInput.value);
  const span = parseFloat(minInput.max) - parseFloat(minInput.min);
  const loPct = ((lo - parseFloat(minInput.min)) / span) * 100;
  const hiPct = ((hi - parseFloat(minInput.min)) / span) * 100;
  const fill = wrap.querySelector(".dr-fill");
  fill.style.left = loPct + "%";
  fill.style.width = Math.max(0, hiPct - loPct) + "%";

  const card = wrap.closest(".endpoint");
  const label = card.querySelector(`[data-val="${wrap.dataset.pair}"]`);
  if (label) label.textContent = lo === hi ? `${lo}` : `${lo} – ${hi}`;
}

function renderEndpoint(card, ep) {
  card.el.querySelector(".name").textContent = ep.name;
  card.el.querySelector(".role-badge").textContent = ep.role;
  card.el.querySelector('[data-c="processed"]').textContent = ep.processed.toLocaleString();
  card.el.querySelector('[data-c="failed"]').textContent = ep.failed.toLocaleString();
  card.el.querySelector('[data-c="sent"]').textContent = ep.sent.toLocaleString();

  setIfNotFocused(card.inputs.messagesPerSecond, ep.messagesPerSecond);
  setIfNotFocused(card.inputs.errorRatePercent, ep.errorRatePercent);
  setPair(card, "processingTimeMinMs", "processingTimeMaxMs", ep.processingTimeMinMs, ep.processingTimeMaxMs);
  setPair(card, "criticalTimeMinMs", "criticalTimeMaxMs", ep.criticalTimeMinMs, ep.criticalTimeMaxMs);
  if (document.activeElement !== card.inputs.enabled) card.inputs.enabled.checked = ep.enabled;
}

function setIfNotFocused(input, value) {
  if (document.activeElement === input) return; // don't fight the user mid-drag
  input.value = value;
  updateValLabel(input);
}

function setPair(card, minKey, maxKey, minVal, maxVal) {
  const minInput = card.inputs[minKey], maxInput = card.inputs[maxKey];
  const active = document.activeElement;
  if (active !== minInput && active !== maxInput) {
    minInput.value = minVal;
    maxInput.value = maxVal;
  }
  updatePairVisuals(minInput.closest(".dual-range"));
}

// ---- flood ----
$("floodStart").addEventListener("click", async () => {
  const body = {
    kind: $("floodKind").value,
    endpoint: $("floodEndpoint").value,
    count: parseInt($("floodCount").value, 10) || 0,
    rate: parseInt($("floodRate").value, 10) || 0
  };
  const res = await post("/api/flood", body);
  if (!res.ok) {
    const j = await res.json().catch(() => ({}));
    $("floodStatus").textContent = "Error: " + (j.error || "could not start flood");
  }
});

function renderFlood(f) {
  if (f.active) {
    const pct = f.target > 0 ? Math.round((f.sent / f.target) * 100) : 0;
    $("floodStatus").textContent = `Flooding ${f.kind} → ${f.endpoint}: ${f.sent.toLocaleString()} / ${f.target.toLocaleString()} (${pct}%)`;
    $("floodBar").style.width = pct + "%";
  } else if (f.target > 0) {
    $("floodStatus").textContent = `Last flood: ${f.sent.toLocaleString()} ${f.kind} message(s) to ${f.endpoint}.`;
    $("floodBar").style.width = "100%";
  }
}

function syncFloodEndpoints(endpoints) {
  const key = endpoints.map((e) => e.name).join(",");
  if (key === floodEndpointsKnown) return;
  floodEndpointsKnown = key;
  const sel = $("floodEndpoint");
  const current = sel.value;
  sel.innerHTML = endpoints.map((e) => `<option value="${e.name}">${e.name}</option>`).join("");
  if (endpoints.some((e) => e.name === current)) sel.value = current;
}

// ---- render snapshot ----
function render(snap) {
  setRunning(snap.running);
  $("transportBadge").textContent = snap.transport;

  $("sentRate").textContent = snap.totals.sentRate.toFixed(0);
  $("processedRate").textContent = snap.totals.processedRate.toFixed(0);
  $("failedRate").textContent = snap.totals.failedRate.toFixed(0);
  $("sentTotal").textContent = snap.totals.sent.toLocaleString() + " total";
  $("processedTotal").textContent = snap.totals.processed.toLocaleString() + " total";
  $("failedTotal").textContent = snap.totals.failed.toLocaleString() + " total";

  for (const ep of snap.endpoints) {
    let card = endpointCards.get(ep.name);
    if (!card) {
      card = buildEndpointCard(ep);
      endpointCards.set(ep.name, card);
    }
    renderEndpoint(card, ep);
  }

  syncFloodEndpoints(snap.endpoints);
  renderFlood(snap.flood);
}

// ---- live updates ----
function setConn(up) {
  const b = $("connBadge");
  b.textContent = up ? "live" : "disconnected";
  b.classList.toggle("up", up);
  b.classList.toggle("down", !up);
}

const connection = new signalR.HubConnectionBuilder()
  .withUrl("/hubs/stats")
  .withAutomaticReconnect()
  .build();

connection.on("snapshot", (snap) => {
  render(snap);
  pushChart(snap.totals.processedRate, snap.totals.failedRate);
});
connection.onreconnecting(() => setConn(false));
connection.onreconnected(() => setConn(true));
connection.onclose(() => setConn(false));

async function start() {
  try {
    const res = await fetch("/api/state");
    if (res.ok) render(await res.json());
  } catch (e) { /* first paint best-effort */ }

  try {
    await connection.start();
    setConn(true);
  } catch (e) {
    setConn(false);
    setTimeout(start, 2000);
  }
}

start();
