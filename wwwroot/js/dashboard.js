(function () {
  const $ = (id) => document.getElementById(id);
  const F = window.BreezeFormat;

  let envelope = null;
  let historyData = null;
  let currentTab = 'panasonic'; // 'ringkasan' | 'panasonic'
  let period = 'day'; // 'day' | 'month'
  let selectedDate = new Date().toISOString().slice(0, 10);
  let energyUnit = 'kwh'; // 'kwh' | 'idr'
  let selectedIndex = 13;
  const visibleSeries = { indoor: true, outdoor: true, target: true };

  function renderState() {
    if (!envelope || !envelope.status) return;
    const st = envelope.status;
    const settings = envelope.settings;

    $('dash-device-model').textContent = st.deviceModel || 'CS-HU10CKJ';
    $('auto-interval-label').textContent = `Otomatis · tiap ${settings.pollIntervalMinutes || 5} menit`;

    const connPill = $('dash-conn-pill');
    connPill.classList.toggle('offline', !st.connected);
    connPill.classList.toggle('demo', Boolean(st.demoMode));
    $('dash-conn-label').textContent = st.demoMode ? 'Mode Demo' : (st.connectionLabel || 'Terhubung');

    $('btn-dash-login').classList.toggle('hidden', Boolean(st.authenticated && !st.demoMode));

    // Sync Tarif input if not currently focused
    if (document.activeElement !== $('tarif-input')) {
      $('tarif-input').value = F.number(settings.tarifPerKwh || 1699.53, 2, 2);
    }

    // Ringkasan live panel
    $('sum-device-title').textContent = `${st.deviceName || 'Panasonic'} · ${st.deviceModel || 'CS-HU10CKJ'}`;
    $('sum-power-btn').textContent = st.power ? 'AC Menyala' : 'AC Mati';
    $('sum-power-btn').style.opacity = st.power ? '1' : '0.6';
    $('sum-target-temp').textContent = F.temp(st.targetTemp);
    $('sum-indoor').textContent = st.insideTemp != null ? `${F.temp(st.insideTemp)} °C` : '—';
    $('sum-outdoor').textContent = st.outsideTemp != null ? `${F.temp(st.outsideTemp)} °C` : '—';

    setQuickChip('sum-eco-btn', 'sum-eco-sw', st.aiEco);
    setQuickChip('sum-nanoe-btn', 'sum-nanoe-sw', st.nanoe);
    setQuickChip('sum-quiet-btn', 'sum-quiet-sw', st.ecoMode === 'Quiet');
    setQuickChip('sum-swing-btn', 'sum-swing-sw', st.swingActive);
  }

  function setQuickChip(btnId, swId, on) {
    $(btnId).classList.toggle('on', Boolean(on));
    $(swId).classList.toggle('on', Boolean(on));
  }

  function renderHistory() {
    if (!historyData) return;
    const h = historyData;
    const isMonth = h.period === 'month';
    const unitWord = isMonth ? 'hari' : 'jam';

    $('date-display').textContent = isMonth ? F.monthYear(h.date) : F.shortDate(h.date);
    $('date-picker').value = h.date;
    $('history-date-caption').textContent = `${h.dateFormatted} · ${h.timezoneLabel}`;

    $('kpi-energy').textContent = F.kwh(h.totalEnergyKwh);
    $('kpi-cost').textContent = F.rupiah(h.estimatedCostRp);
    $('kpi-completeness').textContent = `${h.energyAvailableCount}/${h.totalSlotCount}`;
    $('kpi-completeness-unit').textContent = unitWord;

    // Ringkasan summary sync
    $('sum-energy').textContent = `${F.kwh(h.totalEnergyKwh)} kWh`;
    $('sum-cost').textContent = F.rupiah(h.estimatedCostRp);
    const peak = h.points.reduce((best, p) => (p.energyKwh != null && (!best || p.energyKwh > best.energyKwh) ? p : best), null);
    $('sum-peak').textContent = peak ? `${peak.label} (${F.kwh(peak.energyKwh)} kWh)` : '—';

    // Ensure selectedIndex points to a valid data point if available
    if (selectedIndex < 0 || selectedIndex >= h.points.length || !hasAnyData(h.points[selectedIndex])) {
      const lastWithData = [...h.points].reverse().find((p) => hasAnyData(p));
      selectedIndex = lastWithData ? lastWithData.index : 0;
    }

    $('table-title').textContent = isMonth ? 'Detail per hari' : 'Detail per jam';
    $('table-tz').textContent = h.timezoneLabel;
    $('th-time').textContent = isMonth ? 'Tanggal' : 'Jam';
    $('table-count').textContent = `${h.energyAvailableCount}/${h.totalSlotCount} ${unitWord} dengan energi`;

    renderTempChart();
    renderEnergyChart();
    renderTable();
    renderReadout();
  }

  function hasAnyData(p) {
    return p && (p.insideTemp != null || p.outsideTemp != null || p.targetTemp != null || p.energyKwh != null);
  }

  function selectPoint(idx) {
    if (!historyData || idx < 0 || idx >= historyData.points.length) return;
    selectedIndex = idx;
    renderTempChart();
    renderEnergyChart();
    renderReadout();
    highlightTableRow();
  }

  function renderReadout() {
    if (!historyData) return;
    const p = historyData.points[selectedIndex];
    const el = $('temp-readout');
    if (!p) {
      el.innerHTML = '';
      return;
    }
    const fmtTemp = (v) => (v != null ? `${F.temp(v)} °C` : '—');
    el.innerHTML = `
      <span class="time-tag">${p.fullLabel}</span>
      <span class="val-indoor">Indoor ${fmtTemp(p.insideTemp)}</span>
      <span class="val-outdoor">Outdoor ${fmtTemp(p.outsideTemp)}</span>
      <span class="val-target">Target ${fmtTemp(p.targetTemp)}</span>
    `;
  }

  // Interactive SVG Multi-Series Temperature Chart
  function renderTempChart() {
    const svg = $('temp-chart-svg');
    if (!historyData || !svg) return;

    const points = historyData.points;
    const n = points.length || 24;
    const rect = svg.getBoundingClientRect();
    const W = Math.max(540, Math.round(rect.width || 960));
    const H = 236;
    const padL = 14;
    const padR = 42;
    const padT = 14;
    const padB = 26;
    const plotW = W - padL - padR;
    const plotH = H - padT - padB;

    // Collect Y bounds dynamically with neat 2°C ticks
    const vals = [];
    points.forEach((p) => {
      if (visibleSeries.indoor && p.insideTemp != null) vals.push(p.insideTemp);
      if (visibleSeries.outdoor && p.outsideTemp != null) vals.push(p.outsideTemp);
      if (visibleSeries.target && p.targetTemp != null) vals.push(p.targetTemp);
    });
    const minVal = vals.length ? Math.floor((Math.min(...vals) - 1) / 2) * 2 : 22;
    const maxVal = vals.length ? Math.ceil((Math.max(...vals) + 1) / 2) * 2 : 36;
    const yMin = Math.min(22, minVal);
    const yMax = Math.max(yMin + 6, maxVal);

    const xOf = (i) => padL + (n > 1 ? (i / (n - 1)) * plotW : plotW / 2);
    const yOf = (v) => padT + (1 - (v - yMin) / (yMax - yMin)) * plotH;

    let out = '';

    // Horizontal gridlines & right Y-axis labels
    const yStep = (yMax - yMin) > 16 ? 4 : 2;
    for (let yv = yMin; yv <= yMax; yv += yStep) {
      const y = yOf(yv);
      out += `<line class="chart-grid-line" x1="${padL}" y1="${y}" x2="${W - padR}" y2="${y}" />`;
      out += `<text class="chart-axis-text" x="${W - padR + 8}" y="${y + 4}">${yv}°</text>`;
    }

    // Vertical gridlines & X-axis labels
    const xStep = historyData.period === 'month' ? 5 : 3;
    for (let i = 0; i < n; i += xStep) {
      const x = xOf(i);
      out += `<line class="chart-grid-v" x1="${x}" y1="${padT}" x2="${x}" y2="${H - padB}" />`;
      out += `<text class="chart-axis-text" x="${x}" y="${H - 6}" text-anchor="middle">${points[i].shortLabel}</text>`;
    }

    // Selection crosshair
    if (selectedIndex >= 0 && selectedIndex < n) {
      const cx = xOf(selectedIndex);
      out += `<line class="chart-crosshair" x1="${cx}" y1="${padT}" x2="${cx}" y2="${H - padB}" />`;
    }

    // Gap-aware polyline builder
    const drawSeries = (key, cls, color) => {
      if (!visibleSeries[key]) return;
      let segments = [];
      let current = [];
      points.forEach((p, i) => {
        const val = p[key + 'Temp'];
        if (val != null) {
          current.push([xOf(i), yOf(val), i, val]);
        } else if (current.length) {
          segments.push(current);
          current = [];
        }
      });
      if (current.length) segments.push(current);

      segments.forEach((seg) => {
        if (seg.length > 1) {
          const d = seg.map((pt, idx) => `${idx === 0 ? 'M' : 'L'}${pt[0].toFixed(1)},${pt[1].toFixed(1)}`).join(' ');
          out += `<path class="${cls}" d="${d}" />`;
        }
        seg.forEach(([x, y, i]) => {
          const isSel = i === selectedIndex;
          const r = isSel ? 4.4 : 2.7;
          out += `<circle class="chart-dot ${isSel ? 'selected' : ''}" cx="${x.toFixed(1)}" cy="${y.toFixed(1)}" r="${r}" fill="${color}" style="color:${color}" data-idx="${i}" />`;
        });
      });
    };

    drawSeries('target', 'chart-line-target', '#6118aa');
    drawSeries('indoor', 'chart-line-indoor', '#0065ad');
    drawSeries('outdoor', 'chart-line-outdoor', '#d5700b');

    // Invisible wide hit columns for effortless hover/click selection
    const colW = plotW / Math.max(1, n);
    points.forEach((_, i) => {
      const x = xOf(i) - colW / 2;
      out += `<rect x="${Math.max(padL, x).toFixed(1)}" y="${padT}" width="${colW.toFixed(1)}" height="${plotH}" fill="transparent" style="cursor:pointer" data-idx="${i}" />`;
    });

    svg.setAttribute('viewBox', `0 0 ${W} ${H}`);
    svg.innerHTML = out;
  }

  // Interactive SVG Energy Bar Chart
  function renderEnergyChart() {
    const svg = $('energy-chart-svg');
    if (!historyData || !svg) return;

    const points = historyData.points;
    const n = points.length || 24;
    const rect = svg.getBoundingClientRect();
    const W = Math.max(540, Math.round(rect.width || 960));
    const H = 190;
    const padL = 14;
    const padR = energyUnit === 'idr' ? 62 : 42;
    const padT = 14;
    const padB = 26;
    const plotW = W - padL - padR;
    const plotH = H - padT - padB;

    const rawVals = points.map((p) => (energyUnit === 'idr' ? p.costRp : p.energyKwh));
    const maxRaw = Math.max(0, ...rawVals.filter((v) => v != null));
    const niceMax = computeNiceMax(maxRaw, energyUnit === 'idr');

    const xOf = (i) => padL + (n > 1 ? (i / (n - 1)) * plotW : plotW / 2);
    const yOf = (v) => padT + (1 - v / niceMax) * plotH;

    let out = '';
    const steps = 4;
    for (let s = 0; s <= steps; s++) {
      const val = (niceMax / steps) * s;
      const y = yOf(val);
      out += `<line class="chart-grid-line" x1="${padL}" y1="${y}" x2="${W - padR}" y2="${y}" />`;
      const label = energyUnit === 'idr'
        ? (val === 0 ? '0' : `${F.number(val, 0)}`)
        : (val === 0 ? '0' : F.number(val, 2));
      out += `<text class="chart-axis-text" x="${W - padR + 8}" y="${y + 4}">${label}</text>`;
    }

    const xStep = historyData.period === 'month' ? 5 : 3;
    for (let i = 0; i < n; i += xStep) {
      const x = xOf(i);
      out += `<line class="chart-grid-v" x1="${x}" y1="${padT}" x2="${x}" y2="${H - padB}" />`;
      out += `<text class="chart-axis-text" x="${x}" y="${H - 6}" text-anchor="middle">${points[i].shortLabel}</text>`;
    }

    if (selectedIndex >= 0 && selectedIndex < n) {
      const cx = xOf(selectedIndex);
      out += `<line class="chart-crosshair" x1="${cx}" y1="${padT}" x2="${cx}" y2="${H - padB}" />`;
    }

    const barW = Math.max(5, Math.min(12, (plotW / n) * 0.42));
    points.forEach((p, i) => {
      const v = rawVals[i];
      if (v == null || v <= 0) return;
      const x = xOf(i) - barW / 2;
      const y = yOf(v);
      const bh = Math.max(2, (H - padB) - y);
      const isSel = i === selectedIndex;
      out += `<rect class="energy-bar ${isSel ? 'selected' : ''}" x="${x.toFixed(1)}" y="${y.toFixed(1)}" width="${barW.toFixed(1)}" height="${bh.toFixed(1)}" rx="3" style="animation-delay:${(i * 12)}ms" data-idx="${i}" />`;
    });

    const colW = plotW / Math.max(1, n);
    points.forEach((_, i) => {
      const x = xOf(i) - colW / 2;
      out += `<rect x="${Math.max(padL, x).toFixed(1)}" y="${padT}" width="${colW.toFixed(1)}" height="${plotH}" fill="transparent" style="cursor:pointer" data-idx="${i}" />`;
    });

    svg.setAttribute('viewBox', `0 0 ${W} ${H}`);
    svg.innerHTML = out;
  }

  function computeNiceMax(maxVal, isIdr) {
    if (maxVal <= 0) return isIdr ? 1000 : 0.8;
    if (isIdr) {
      const step = maxVal > 10000 ? 5000 : maxVal > 2000 ? 1000 : 500;
      return Math.ceil((maxVal * 1.15) / step) * step;
    }
    const step = maxVal > 2 ? 1.0 : maxVal > 0.8 ? 0.4 : 0.2;
    return Math.ceil((maxVal * 1.15) / step) * step;
  }

  function renderTable() {
    const tbody = $('detail-tbody');
    if (!historyData || !tbody) return;
    tbody.innerHTML = '';

    historyData.points.forEach((p) => {
      const tr = document.createElement('tr');
      tr.dataset.idx = String(p.index);
      if (p.index === selectedIndex) tr.classList.add('selected');

      const flagHtml = (val) => {
        if (val === true) return '<span class="pill-flag on">Aktif</span>';
        if (val === false) return '<span class="pill-flag">Off</span>';
        return '<span class="pill-flag">—</span>';
      };

      tr.innerHTML = `
        <td>${p.label}</td>
        <td class="${p.insideTemp == null ? 'muted' : ''}">${F.temp(p.insideTemp)}</td>
        <td class="${p.outsideTemp == null ? 'muted' : ''}">${F.temp(p.outsideTemp)}</td>
        <td class="${p.targetTemp == null ? 'muted' : ''}">${F.temp(p.targetTemp)}</td>
        <td class="col-center">${flagHtml(p.quiet)}</td>
        <td class="col-center">${flagHtml(p.eco)}</td>
        <td class="${p.energyKwh == null ? 'muted' : ''}">${F.kwh(p.energyKwh)}</td>
        <td class="${p.costRp == null ? 'muted' : ''}">${p.costRp != null ? F.rupiah(p.costRp, false) : '—'}</td>
      `;
      tr.addEventListener('click', () => selectPoint(p.index));
      tbody.appendChild(tr);
    });
  }

  function highlightTableRow() {
    const rows = $('detail-tbody')?.querySelectorAll('tr') || [];
    rows.forEach((r) => r.classList.toggle('selected', Number(r.dataset.idx) === selectedIndex));
  }

  async function fetchHistory() {
    $('fetch-icon').classList.add('spinning');
    try {
      const parsedTarif = F.parseIndonesianNumber($('tarif-input').value);
      const tarif = Number.isFinite(parsedTarif) && parsedTarif > 0
        ? parsedTarif
        : (envelope?.settings?.tarifPerKwh || 1699.53);

      historyData = await window.BreezeBridge.invoke('getHistory', {
        period,
        date: selectedDate,
        tarifPerKwh: tarif
      });
      renderHistory();
    } catch (err) {
      window.BreezeBridge.toast(err.message || 'Gagal membaca histori Comfort Cloud', 'error');
    } finally {
      setTimeout(() => $('fetch-icon').classList.remove('spinning'), 320);
    }
  }

  function shiftDate(delta) {
    const [y, m, d] = selectedDate.split('-').map(Number);
    const dt = new Date(y, m - 1, d);
    if (period === 'month') dt.setMonth(dt.getMonth() + delta);
    else dt.setDate(dt.getDate() + delta);

    const yyyy = dt.getFullYear();
    const mm = String(dt.getMonth() + 1).padStart(2, '0');
    const dd = String(dt.getDate()).padStart(2, '0');
    selectedDate = `${yyyy}-${mm}-${dd}`;
    fetchHistory();
  }

  async function sendControl(patch) {
    const next = await window.BreezeBridge.invoke('control', patch);
    if (next && next.status) {
      envelope = next;
      renderState();
    }
  }

  function bindEvents() {
    $('tab-ringkasan').addEventListener('click', () => switchTab('ringkasan'));
    $('tab-panasonic').addEventListener('click', () => switchTab('panasonic'));

    $('period-day').addEventListener('click', () => {
      period = 'day';
      $('period-day').classList.add('active');
      $('period-month').classList.remove('active');
      fetchHistory();
    });
    $('period-month').addEventListener('click', () => {
      period = 'month';
      $('period-month').classList.add('active');
      $('period-day').classList.remove('active');
      fetchHistory();
    });

    $('date-prev').addEventListener('click', () => shiftDate(-1));
    $('date-next').addEventListener('click', () => shiftDate(1));
    $('date-picker').addEventListener('change', (e) => {
      if (e.target.value) {
        selectedDate = e.target.value;
        fetchHistory();
      }
    });

    $('tarif-input').addEventListener('keydown', (e) => {
      if (e.key === 'Enter') {
        e.target.blur();
        fetchHistory();
      }
    });
    $('tarif-input').addEventListener('blur', () => {
      const parsed = F.parseIndonesianNumber($('tarif-input').value);
      if (Number.isFinite(parsed) && parsed > 0) {
        $('tarif-input').value = F.number(parsed, 2, 2);
        fetchHistory();
      }
    });

    $('btn-fetch-history').addEventListener('click', fetchHistory);
    $('btn-dash-login').addEventListener('click', () => window.BreezeBridge.invoke('startLogin'));

    // Series toggles
    ['indoor', 'outdoor', 'target'].forEach((key) => {
      $(`toggle-${key}`).addEventListener('click', () => {
        visibleSeries[key] = !visibleSeries[key];
        $(`toggle-${key}`).classList.toggle('active', visibleSeries[key]);
        renderTempChart();
      });
    });

    // Energy unit toggle
    $('unit-kwh').addEventListener('click', () => {
      energyUnit = 'kwh';
      $('unit-kwh').classList.add('active');
      $('unit-idr').classList.remove('active');
      renderEnergyChart();
    });
    $('unit-idr').addEventListener('click', () => {
      energyUnit = 'idr';
      $('unit-idr').classList.add('active');
      $('unit-kwh').classList.remove('active');
      renderEnergyChart();
    });

    // Chart hover & click delegation
    const bindChartInteraction = (svgId) => {
      const svg = $(svgId);
      svg.addEventListener('click', (e) => {
        const idx = e.target?.dataset?.idx;
        if (idx !== undefined) selectPoint(Number(idx));
      });
      svg.addEventListener('mousemove', (e) => {
        const idx = e.target?.dataset?.idx;
        if (idx !== undefined && Number(idx) !== selectedIndex) {
          selectPoint(Number(idx));
        }
      });
    };
    bindChartInteraction('temp-chart-svg');
    bindChartInteraction('energy-chart-svg');

    // Ringkasan quick controls
    $('sum-power-btn').addEventListener('click', () => envelope && sendControl({ power: !envelope.status.power }));
    $('sum-temp-down').addEventListener('click', () => envelope && sendControl({ targetTemp: Math.max(16, envelope.status.targetTemp - 0.5) }));
    $('sum-temp-up').addEventListener('click', () => envelope && sendControl({ targetTemp: Math.min(30, envelope.status.targetTemp + 0.5) }));
    $('sum-eco-btn').addEventListener('click', () => envelope && sendControl({ aiEco: !envelope.status.aiEco }));
    $('sum-nanoe-btn').addEventListener('click', () => envelope && sendControl({ nanoe: !envelope.status.nanoe }));
    $('sum-quiet-btn').addEventListener('click', () => envelope && sendControl({ ecoMode: envelope.status.ecoMode === 'Quiet' ? 'Auto' : 'Quiet' }));
    $('sum-swing-btn').addEventListener('click', () => envelope && sendControl({ swingActive: !envelope.status.swingActive }));

    // Re-render crisp SVG viewBoxes on window resize
    let resizeTimer;
    window.addEventListener('resize', () => {
      clearTimeout(resizeTimer);
      resizeTimer = setTimeout(() => {
        renderTempChart();
        renderEnergyChart();
      }, 80);
    });
  }

  function switchTab(tab) {
    currentTab = tab;
    $('tab-ringkasan').classList.toggle('active', tab === 'ringkasan');
    $('tab-panasonic').classList.toggle('active', tab === 'panasonic');
    $('view-ringkasan').classList.toggle('hidden', tab !== 'ringkasan');
    $('view-panasonic').classList.toggle('hidden', tab !== 'panasonic');
    if (tab === 'panasonic') {
      renderTempChart();
      renderEnergyChart();
    }
  }

  window.BreezeBridge.on('state', (next) => {
    envelope = next;
    renderState();
  });

  window.BreezeBridge.on('history', (hist) => {
    historyData = hist;
    renderHistory();
  });

  async function init() {
    bindEvents();
    envelope = await window.BreezeBridge.invoke('getState');
    renderState();
    await fetchHistory();
  }

  init();
})();
