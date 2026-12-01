// Unified IPC bridge for Microsoft Edge WebView2 with seamless Demo fallback for browser preview

(function () {
  const hasWebView = Boolean(window.chrome && window.chrome.webview);
  const pending = new Map();
  const listeners = new Map();
  let reqSeq = 1;

  function emit(type, data) {
    const set = listeners.get(type);
    if (!set) return;
    set.forEach((fn) => {
      try { fn(data); } catch (err) { console.error('[BreezeBridge]', err); }
    });
  }

  if (hasWebView) {
    window.chrome.webview.addEventListener('message', (event) => {
      const msg = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
      if (!msg) return;
      if (msg.type === 'response' && msg.requestId && pending.has(msg.requestId)) {
        const { resolve, reject } = pending.get(msg.requestId);
        pending.delete(msg.requestId);
        if (msg.ok) resolve(msg.data);
        else reject(new Error(msg.error || 'Terjadi kesalahan pada Breeze.'));
        return;
      }
      if (msg.type) {
        emit(msg.type, msg.data);
      }
    });
  }

  // Fallback local demo state when opened directly in a regular browser outside WebView2
  const demoState = {
    status: {
      connected: true,
      demoMode: true,
      authenticated: false,
      connectionLabel: 'Terhubung',
      deviceGuid: 'demo-cs-hu10ckj',
      deviceName: 'Panasonic',
      deviceModel: 'CS-HU10CKJ',
      power: true,
      mode: 'Cool',
      targetTemp: 26,
      insideTemp: 26,
      outsideTemp: 30,
      fanSpeed: 3,
      ecoMode: 'Auto',
      aiEco: true,
      nanoe: true,
      swingActive: true,
      swingUD: 'Swing',
      swingLR: 'Auto',
      iAutoX: false,
      insideCleaning: false,
      timerActive: false,
      timerAction: 'off',
      timerDurationMinutes: 0,
      timerEndIso: null,
      todayEnergyKwh: 2.425,
      todayEstimatedCostRp: 4121.36,
      todaySparkline: [0.16, 0.02, 0.01, 0.01, 0.01, 1.0, 0.94, 0.63, 0, 0, 0, 0],
      activePresetId: null,
      lastUpdatedLabel: 'Dibaca 16.14 WIB',
      timezoneLabel: 'WIB',
      isSyncing: false,
      lastError: null
    },
    devices: [
      { id: 'demo-hu10ckj', guid: 'demo-cs-hu10ckj', name: 'Panasonic', model: 'CS-HU10CKJ', group: 'Kamar Utama' }
    ],
    settings: {
      tarifPerKwh: 1699.53,
      selectedDeviceGuid: 'demo-cs-hu10ckj',
      demoMode: true,
      pollIntervalMinutes: 5,
      launchAtStartup: false,
      presets: [
        { id: 'sleep', name: 'Tidur Nyaman', description: '26 °C · Quiet · AI ECO · nanoe X', mode: 'Cool', targetTemp: 26, fanSpeed: 2, ecoMode: 'Quiet', aiEco: true, nanoe: true, swingActive: false },
        { id: 'work', name: 'Kerja Fokus', description: '25 °C · Level 3 · AI ECO · Swing', mode: 'Cool', targetTemp: 25, fanSpeed: 3, ecoMode: 'Auto', aiEco: true, nanoe: true, swingActive: true },
        { id: 'turbo', name: 'Cepat Dingin', description: '22 °C · Level 5 · Swing', mode: 'Cool', targetTemp: 22, fanSpeed: 5, ecoMode: 'Auto', aiEco: false, nanoe: true, swingActive: true },
        { id: 'eco', name: 'Hemat Daya', description: '27 °C · Level 1 · AI ECO', mode: 'Cool', targetTemp: 27, fanSpeed: 1, ecoMode: 'Auto', aiEco: true, nanoe: true, swingActive: true },
        { id: 'purify', name: 'Murni Udara', description: 'Fan Mode · nanoe X · Quiet', mode: 'Fan', targetTemp: 26, fanSpeed: 2, ecoMode: 'Quiet', aiEco: false, nanoe: true, swingActive: true }
      ]
    },
    update: {
      currentVersion: '1.0.1',
      latestVersion: '1.0.1',
      updateAvailable: false,
      repo: 'pipskiyy/breeze-windows',
      status: 'up_to_date',
      message: 'Sudah versi terbaru (v1.0.1)'
    }
  };

  function buildDemoHistory(period, dateStr, tarif) {
    const isMonth = period === 'month';
    const dStr = dateStr || new Date().toISOString().slice(0, 10);
    const [yr, mo, dy] = dStr.split('-').map(Number);

    if (!isMonth) {
      const profile = [
        [23.25, 26.33, 26, 0.128, true, true],
        [25.00, null,  26, 0.012, true, true],
        [25.00, null,  26, 0.010, true, true],
        [25.00, null,  26, 0.005, true, true],
        [25.00, null,  26, 0.001, true, true],
        [25.00, null,  26, 0.001, true, true],
        [25.00, null,  26, 0.001, null, null],
        [26.50, null,  26, 0.001, null, null],
        [28.75, null,  26, 0.001, null, null],
        [30.75, null,  26, 0.001, null, null],
        [30.75, 34.50, 26, 0.215, false, true],
        [28.00, 34.80, 26, 0.665, false, false],
        [27.25, 34.80, 26, 0.662, false, true],
        [26.00, 34.00, 26, 0.168, true, true],
        [27.00, 29.40, 26, 0.312, true, true],
        [27.00, 30.00, 26, 0.241, true, true]
      ];
      let total = 0;
      let avail = 0;
      const points = [];
      for (let h = 0; h < 24; h++) {
        const row = profile[h] || [null, null, null, null, null, null];
        const hh = String(h).padStart(2, '0');
        const kwh = row[3];
        if (kwh !== null) { total += kwh; avail++; }
        points.push({
          index: h,
          label: `${hh}.00`,
          shortLabel: hh,
          fullLabel: `Jam ${hh}.00 WIB`,
          insideTemp: row[0],
          outsideTemp: row[1],
          targetTemp: row[2],
          energyKwh: kwh,
          costRp: kwh !== null ? Math.round(kwh * tarif * 100) / 100 : null,
          quiet: row[4],
          eco: row[5]
        });
      }
      return {
        period: 'day',
        date: dStr,
        dateFormatted: window.BreezeFormat.longDate(dStr),
        timezoneLabel: 'WIB',
        tarifPerKwh: tarif,
        totalEnergyKwh: Math.round(total * 1000) / 1000,
        estimatedCostRp: Math.round(total * tarif * 100) / 100,
        energyAvailableCount: avail,
        totalSlotCount: 24,
        isDemo: true,
        points
      };
    }

    const daysInMonth = new Date(yr, mo, 0).getDate();
    const points = [];
    let total = 0;
    let avail = 0;
    for (let d = 1; d <= daysInMonth; d++) {
      const hasData = d <= (dy || daysInMonth);
      const kwh = hasData ? Math.round((1.9 + ((d * 17) % 28) * 0.11) * 1000) / 1000 : null;
      if (kwh !== null) { total += kwh; avail++; }
      const dd = String(d).padStart(2, '0');
      const monthShort = new Date(yr, mo - 1, d).toLocaleDateString('id-ID', { month: 'short' });
      points.push({
        index: d - 1,
        label: `${dd} ${monthShort}`,
        shortLabel: dd,
        fullLabel: `${dd} ${window.BreezeFormat.monthYear(dStr)}`,
        insideTemp: hasData ? Math.round((25.2 + ((d * 7) % 10) * 0.22) * 100) / 100 : null,
        outsideTemp: hasData ? Math.round((29.5 + ((d * 11) % 12) * 0.42) * 100) / 100 : null,
        targetTemp: hasData ? 26 : null,
        energyKwh: kwh,
        costRp: kwh !== null ? Math.round(kwh * tarif * 100) / 100 : null,
        quiet: hasData ? d % 2 === 0 : null,
        eco: hasData ? true : null
      });
    }
    return {
      period: 'month',
      date: dStr,
      dateFormatted: window.BreezeFormat.monthYear(dStr),
      timezoneLabel: 'WIB',
      tarifPerKwh: tarif,
      totalEnergyKwh: Math.round(total * 1000) / 1000,
      estimatedCostRp: Math.round(total * tarif * 100) / 100,
      energyAvailableCount: avail,
      totalSlotCount: daysInMonth,
      isDemo: true,
      points
    };
  }

  let mockCountdownHandle = null;

  async function mockInvoke(action, payload) {
    if (action === 'getState') return JSON.parse(JSON.stringify(demoState));
    if (action === 'refresh') {
      const now = new Date();
      const hh = String(now.getHours()).padStart(2, '0');
      const mm = String(now.getMinutes()).padStart(2, '0');
      demoState.status.lastUpdatedLabel = `Dibaca ${hh}.${mm} WIB`;
      emit('state', JSON.parse(JSON.stringify(demoState)));
      return JSON.parse(JSON.stringify(demoState));
    }
    if (action === 'control' && payload) {
      Object.assign(demoState.status, payload);
      if (payload.targetTemp !== undefined && !demoState.status.power) demoState.status.power = true;
      if (payload.mode !== undefined) demoState.status.power = true;
      if (payload.swingActive !== undefined) {
        demoState.status.swingUD = payload.swingActive ? 'Swing' : 'Mid';
        demoState.status.swingLR = payload.swingActive ? 'Auto' : 'Mid';
      } else if (payload.swingUD !== undefined || payload.swingLR !== undefined) {
        demoState.status.swingActive = demoState.status.swingUD === 'Auto' || demoState.status.swingUD === 'Swing' || demoState.status.swingLR === 'Auto';
      }
      emit('state', JSON.parse(JSON.stringify(demoState)));
      return JSON.parse(JSON.stringify(demoState));
    }
    if (action === 'setTimer' && payload) {
      if (mockCountdownHandle) clearTimeout(mockCountdownHandle);
      const mins = Math.max(1, Math.min(720, Number(payload.minutes) || 60));
      const act = payload.action === 'on' ? 'on' : 'off';
      const endMs = Date.now() + mins * 60000;
      demoState.status.timerActive = true;
      demoState.status.timerAction = act;
      demoState.status.timerDurationMinutes = mins;
      demoState.status.timerEndIso = new Date(endMs).toISOString();
      mockCountdownHandle = setTimeout(() => {
        demoState.status.timerActive = false;
        demoState.status.timerDurationMinutes = 0;
        demoState.status.timerEndIso = null;
        demoState.status.power = act === 'on';
        emit('state', JSON.parse(JSON.stringify(demoState)));
        emit('toast', { message: act === 'on' ? 'Timer selesai — AC dinyalakan' : 'Timer selesai — AC dimatikan', kind: 'info' });
      }, mins * 60000);
      emit('state', JSON.parse(JSON.stringify(demoState)));
      const durText = mins >= 60 ? `${Math.floor(mins / 60)} jam${mins % 60 ? ` ${mins % 60} mnt` : ''}` : `${mins} menit`;
      emit('toast', { message: `Timer aktif: ${act === 'on' ? 'Nyalakan' : 'Matikan'} AC dalam ${durText}`, kind: 'info' });
      return JSON.parse(JSON.stringify(demoState));
    }
    if (action === 'cancelTimer') {
      if (mockCountdownHandle) clearTimeout(mockCountdownHandle);
      mockCountdownHandle = null;
      demoState.status.timerActive = false;
      demoState.status.timerDurationMinutes = 0;
      demoState.status.timerEndIso = null;
      emit('state', JSON.parse(JSON.stringify(demoState)));
      emit('toast', { message: 'Timer dibatalkan', kind: 'info' });
      return JSON.parse(JSON.stringify(demoState));
    }
    if (action === 'applyPreset' && payload) {
      const preset = demoState.settings.presets.find((p) => p.id === payload.presetId);
      if (preset) {
        Object.assign(demoState.status, {
          power: true,
          mode: preset.mode,
          targetTemp: preset.targetTemp,
          fanSpeed: preset.fanSpeed,
          ecoMode: preset.ecoMode,
          aiEco: preset.aiEco,
          nanoe: preset.nanoe,
          swingActive: preset.swingActive,
          activePresetId: preset.id
        });
        emit('state', JSON.parse(JSON.stringify(demoState)));
      }
      return JSON.parse(JSON.stringify(demoState));
    }
    if (action === 'getHistory' && payload) {
      const tarif = payload.tarifPerKwh || demoState.settings.tarifPerKwh;
      demoState.settings.tarifPerKwh = tarif;
      return buildDemoHistory(payload.period || 'day', payload.date, tarif);
    }
    if (action === 'updateSettings' && payload) {
      Object.assign(demoState.settings, payload);
      emit('state', JSON.parse(JSON.stringify(demoState)));
      return JSON.parse(JSON.stringify(demoState));
    }
    if (action === 'openDashboard') {
      window.open('dashboard.html', '_blank');
      return { ok: true };
    }
    if (action === 'startLogin') {
      emit('toast', { message: 'Login Panasonic ID tersedia saat dijalankan di aplikasi Windows Breeze.', kind: 'info' });
      return { ok: true };
    }
    return { ok: true };
  }

  function showToast(message, kind = 'info') {
    let container = document.getElementById('toast-container');
    if (!container) {
      container = document.createElement('div');
      container.id = 'toast-container';
      container.className = 'toast-container';
      document.body.appendChild(container);
    }
    const item = document.createElement('div');
    item.className = `toast-item ${kind}`;
    item.textContent = message;
    container.appendChild(item);
    setTimeout(() => {
      item.classList.add('out');
      setTimeout(() => item.remove(), 220);
    }, 2800);
  }

  window.BreezeBridge = {
    isNative: hasWebView,
    invoke(action, payload = {}) {
      if (!hasWebView) return mockInvoke(action, payload);
      const requestId = `req_${reqSeq++}`;
      return new Promise((resolve, reject) => {
        pending.set(requestId, { resolve, reject });
        window.chrome.webview.postMessage({ action, payload, requestId });
      });
    },
    on(type, fn) {
      if (!listeners.has(type)) listeners.set(type, new Set());
      listeners.get(type).add(fn);
      return () => listeners.get(type)?.delete(fn);
    },
    toast: showToast
  };

  window.BreezeBridge.on('toast', (t) => {
    if (t && t.message) showToast(t.message, t.kind || 'info');
  });
})();
