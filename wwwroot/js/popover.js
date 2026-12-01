(function () {
  const MIN_TEMP = 16;
  const MAX_TEMP = 30;

  let envelope = null;
  let draftTemp = null;
  let isDragging = false;
  let commitTimer = null;
  let activeSubPage = null; // 'mode' | 'fan' | 'swing' | 'timer' | 'preset' | 'settings' | 'more' | null
  let swingTab = 'vertical'; // 'vertical' | 'horizontal'
  let timerActionDraft = 'off'; // 'off' | 'on'
  let timerTickInterval = null;

  const $ = (id) => document.getElementById(id);

  // Unified 1.8px Lucide-style geometric line icons (100% consistent across all panels)
  const ICONS = {
    // AC Operation Modes
    Cool: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 2.5v19M3.8 7.25l16.4 9.5M20.2 7.25l-16.4 9.5"/><path d="m9.5 3.8 2.5 2.4 2.5-2.4M9.5 20.2l2.5-2.4 2.5 2.4"/><path d="M17.8 6 17 9.1l3.1.8M6.2 18 7 14.9l-3.1-.8"/><path d="M17.8 18 17 14.9l3.1-.8M6.2 6 7 9.1l-3.1.8"/></svg>`,
    iAutoX: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M13 2 3 14h9l-1 8 10-12h-9l1-8z"/></svg>`,
    Auto: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12a9 9 0 0 0-9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/><path d="M3 12a9 9 0 0 0 9 9 9.75 9.75 0 0 0 6.74-2.74L21 16"/><path d="M16 16h5v5"/></svg>`,
    Dry: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 2.69l5.66 5.66a8 8 0 1 1-11.31 0z"/></svg>`,
    Fan: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M17.7 7.7a2.5 2.5 0 1 1 1.8 4.3H2"/><path d="M9.6 4.6A2 2 0 1 1 11 8H2"/><path d="M12.6 19.4A2 2 0 1 0 14 16H2"/></svg>`,

    // Quiet toggle
    Quiet: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z"/></svg>`,

    // Pure Geometric Directional Arrows for Swing
    SwingAuto: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12a9 9 0 0 0-9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/><path d="M3 12a9 9 0 0 0 9 9 9.75 9.75 0 0 0 6.74-2.74L21 16"/><path d="M16 16h5v5"/></svg>`,
    SwingV: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 4v16"/><path d="m8 8 4-4 4 4"/><path d="m8 16 4 4 4-4"/></svg>`,
    SwingH: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M4 12h16"/><path d="m8 8-4 4 4 4"/><path d="m16 8 4 4-4 4"/></svg>`,
    ArrowUp: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 19V5"/><path d="m5 12 7-7 7 7"/></svg>`,
    ArrowUpRight: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M7 17 17 7"/><path d="M7 7h10v10"/></svg>`,
    ArrowRight: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M5 12h14"/><path d="m12 5 7 7-7 7"/></svg>`,
    ArrowDown: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 5v14"/><path d="m19 12-7 7-7-7"/></svg>`,
    ArrowLeft: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M19 12H5"/><path d="m12 19-7-7 7-7"/></svg>`,
    ArrowDownLeft: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M17 7 7 17"/><path d="M17 17H7V7"/></svg>`,
    ArrowDownRight: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="m7 7 10 10"/><path d="M17 7v10H7"/></svg>`,

    // Utility
    Clock: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="13" r="8"/><path d="M12 9v4l2.5 1.5"/><path d="M9 2h6"/></svg>`,
    Sparkle: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 3l1.7 4.8L18.5 9.5l-4.8 1.7L12 16l-1.7-4.8L5.5 9.5l4.8-1.7L12 3Z"/></svg>`,
    Chart: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M3 3v18h18"/><path d="m7 15 4-4 3 3 6-6"/></svg>`
  };

  const FAN_DESC = {
    1: 'Sangat pelan · Hembusan lembut',
    2: 'Pelan · Nyaman untuk santai',
    3: 'Sedang · Hembusan seimbang',
    4: 'Kencang · Pendinginan lebih cepat',
    5: 'Maksimal · Aliran udara penuh'
  };

  function buildSliderTicks() {
    const host = $('temp-slider-ticks');
    host.innerHTML = '';
    for (let i = 0; i < 29; i++) {
      host.appendChild(document.createElement('span'));
    }
  }

  function updateTimerReadouts() {
    if (!envelope || !envelope.status) return;
    const st = envelope.status;
    const timerBtn = $('btn-timer');
    const timerLbl = $('timer-label');
    if (st.timerActive && st.timerEndIso) {
      const rem = window.BreezeFormat.timerRemaining(st.timerEndIso);
      timerBtn.classList.add('is-active');
      timerLbl.textContent = rem || 'Aktif';
      timerBtn.title = `Timer: ${st.timerAction === 'on' ? 'Nyalakan' : 'Matikan'} AC (${rem})`;
    } else {
      timerBtn.classList.remove('is-active');
      timerLbl.textContent = 'Timer';
      timerBtn.title = 'Atur Timer Otomatis AC';
    }

    if (activeSubPage === 'timer') {
      const badge = document.getElementById('timer-live-badge');
      if (badge && st.timerActive && st.timerEndIso) {
        badge.textContent = `${st.timerAction === 'on' ? 'Nyala' : 'Mati'} · ${window.BreezeFormat.timerRemaining(st.timerEndIso)}`;
      }
    }
  }

  function syncTimerTicker() {
    const active = Boolean(envelope?.status?.timerActive && envelope?.status?.timerEndIso);
    if (active && !timerTickInterval) {
      timerTickInterval = setInterval(updateTimerReadouts, 1000);
    } else if (!active && timerTickInterval) {
      clearInterval(timerTickInterval);
      timerTickInterval = null;
    }
  }

  function render() {
    if (!envelope || !envelope.status) return;
    const st = envelope.status;
    const shell = $('popover-shell');
    shell.classList.toggle('is-off', !st.power);

    $('device-name').textContent = st.deviceName || 'Panasonic';
    $('device-model').textContent = st.deviceModel || 'CS-HU10CKJ';

    const connPill = $('conn-pill');
    connPill.classList.toggle('offline', !st.connected);
    connPill.classList.toggle('demo', Boolean(st.demoMode));
    $('conn-label').textContent = st.demoMode ? 'Mode Demo' : (st.connectionLabel || 'Terhubung');

    $('btn-power').classList.toggle('off', !st.power);
    $('indoor-temp').textContent = st.insideTemp != null ? window.BreezeFormat.temp(st.insideTemp) : '—';
    $('outdoor-temp').textContent = st.outsideTemp != null ? window.BreezeFormat.temp(st.outsideTemp) : '—';

    const displayTemp = draftTemp !== null ? draftTemp : st.targetTemp;
    $('target-temp-num').textContent = window.BreezeFormat.temp(displayTemp);
    $('ac-led-temp').textContent = st.power ? `${window.BreezeFormat.temp(displayTemp)}°` : 'OFF';
    $('ac-led-temp').setAttribute('fill', st.power ? '#009735' : '#7b8578');

    const fanLevel = Math.max(1, Math.min(5, Number(st.fanSpeed) || 3));
    const isQuiet = st.power && st.ecoMode === 'Quiet';

    const liveTag = $('live-mode-tag');
    if (liveTag) {
      const fTag = isQuiet ? 'QUIET' : `L${fanLevel}`;
      liveTag.textContent = st.power ? `${window.BreezeFormat.modeLabel(st.mode).toUpperCase()} · ${fTag}` : 'STANDBY';
    }

    const flowGroup = $('airflow-group');
    const flowDuration = isQuiet
      ? '3.2s'
      : (fanLevel >= 4 ? '1.35s' : fanLevel === 3 ? '1.95s' : fanLevel === 2 ? '2.4s' : '2.7s');
    flowGroup.style.setProperty('--flow-duration', flowDuration);
    flowGroup.classList.toggle('swinging', Boolean(st.power && st.swingActive));
    $('nanoe-particles').classList.toggle('hidden', !st.nanoe);

    $('btn-eco').classList.toggle('inactive', !st.aiEco);
    $('btn-eco').setAttribute('aria-checked', String(Boolean(st.aiEco)));
    $('eco-switch').classList.toggle('on', Boolean(st.aiEco));

    updateSliderVisual(displayTemp);
    $('ac-state-caption').textContent = st.isSyncing
      ? 'Menyinkronkan...'
      : (draftTemp !== null
        ? `Mengatur ${window.BreezeFormat.temp(draftTemp)} °C...`
        : (st.power ? 'AC menyala' : 'AC mati'));

    const modeTile = $('tile-mode');
    modeTile.classList.toggle('active', st.power);
    $('tile-mode-icon').innerHTML = ICONS[st.mode] || ICONS.Cool;
    $('tile-mode-label').textContent = window.BreezeFormat.modeLabel(st.mode);

    // Fan tile: DISABLED when Quiet mode is active
    const fanTile = $('tile-fan');
    const fanIcon = $('tile-fan-icon');
    fanTile.disabled = isQuiet;
    fanTile.classList.toggle('is-disabled', isQuiet);
    fanTile.classList.toggle('active', st.power && !isQuiet);
    fanTile.title = isQuiet
      ? 'Nonaktifkan Quiet untuk mengatur kecepatan kipas'
      : 'Pilih Kecepatan Kipas (Level 1–5)';
    $('tile-fan-label').textContent = window.BreezeFormat.fanLabel(fanLevel);

    const spinDuration = fanLevel === 5 ? '0.9s' : fanLevel === 4 ? '1.2s' : fanLevel === 3 ? '1.7s' : fanLevel === 2 ? '2.3s' : '2.7s';
    fanIcon.style.setProperty('--fan-spin-duration', spinDuration);
    fanIcon.classList.toggle('spinning-fan', Boolean(st.power && !isQuiet));

    if (isQuiet && activeSubPage === 'fan') {
      closeLowerSub();
    }

    const quietTile = $('tile-quiet');
    quietTile.classList.toggle('active', isQuiet);
    quietTile.classList.toggle('is-toggled', isQuiet);
    $('tile-quiet-icon').innerHTML = ICONS.Quiet;
    $('tile-quiet-label').textContent = 'Quiet';

    const swingTile = $('tile-swing');
    swingTile.classList.toggle('active', Boolean(st.power && st.swingActive));
    $('tile-swing-label').textContent = st.swingActive ? 'Swing' : 'Tetap';

    const matchedPreset = (envelope.settings?.presets || []).find((p) => p.id === st.activePresetId);
    $('preset-label').textContent = matchedPreset ? matchedPreset.name : 'Preset';

    updateTimerReadouts();
    syncTimerTicker();

    $('btn-nanoe').classList.toggle('inactive', !st.nanoe);
    $('btn-nanoe').setAttribute('aria-checked', String(Boolean(st.nanoe)));
    $('nanoe-switch').classList.toggle('on', Boolean(st.nanoe));

    // Today Energy Mini Telemetry Card
    const kwhEl = $('em-kwh');
    const costEl = $('em-cost');
    const sparkEl = $('em-spark');
    if (kwhEl && costEl) {
      kwhEl.textContent = st.todayEnergyKwh != null
        ? `${window.BreezeFormat.number(st.todayEnergyKwh, 2)} kWh`
        : '— kWh';
      costEl.textContent = st.todayEstimatedCostRp != null
        ? window.BreezeFormat.rupiah(Math.round(st.todayEstimatedCostRp))
        : 'Rp—';
    }
    if (sparkEl) {
      const bars = Array.isArray(st.todaySparkline) && st.todaySparkline.length > 0
        ? st.todaySparkline
        : [0.16, 0.04, 0.04, 0.04, 0.04, 1.0, 0.94, 0.63, 0, 0, 0, 0];
      const maxVal = Math.max(...bars, 0.01);
      sparkEl.innerHTML = bars.map((v) => {
        const px = v > 0 ? Math.max(4, Math.round((v / maxVal) * 22)) : 3;
        const cls = v >= maxVal * 0.9 && v > 0 ? 'peak' : (v > 0 ? 'lit' : '');
        return `<span class="${cls}" style="height:${px}px"></span>`;
      }).join('');
    }

    $('sync-label').textContent = st.lastUpdatedLabel || 'Terhubung';
    $('refresh-icon').classList.toggle('spinning', Boolean(st.isSyncing));

    const settingsBtn = $('btn-settings');
    if (settingsBtn) {
      const hasUpd = Boolean(envelope.update?.updateAvailable);
      settingsBtn.classList.toggle('has-update', hasUpd);
      settingsBtn.title = hasUpd
        ? `Update Breeze v${envelope.update.latestVersion} tersedia!`
        : 'Pengaturan & Akun Panasonic ID';
    }

    if (activeSubPage) {
      renderLowerSub(activeSubPage);
    }
  }

  function updateSliderVisual(temp) {
    const pct = Math.max(0, Math.min(100, ((temp - MIN_TEMP) / (MAX_TEMP - MIN_TEMP)) * 100));
    $('temp-slider-fill').style.width = `${pct}%`;
    $('temp-slider-thumb').style.left = `calc(${pct}% * 0.92 + 4%)`;
    $('temp-slider').setAttribute('aria-valuenow', String(temp));
  }

  function popTempNumber() {
    const el = $('target-temp-num');
    el.classList.remove('pop');
    void el.offsetWidth;
    el.classList.add('pop');
    setTimeout(() => el.classList.remove('pop'), 180);
  }

  async function sendControl(patch) {
    try {
      const next = await window.BreezeBridge.invoke('control', patch);
      if (next && next.status) {
        envelope = next;
        render();
      }
    } catch (err) {
      window.BreezeBridge.toast(err.message || 'Gagal mengirim perintah ke AC', 'error');
    }
  }

  async function sendSetTimer(action, minutes) {
    try {
      const next = await window.BreezeBridge.invoke('setTimer', { action, minutes });
      if (next && next.status) {
        envelope = next;
        render();
      }
    } catch (err) {
      window.BreezeBridge.toast(err.message || 'Gagal mengatur timer', 'error');
    }
  }

  async function sendCancelTimer() {
    try {
      const next = await window.BreezeBridge.invoke('cancelTimer');
      if (next && next.status) {
        envelope = next;
        render();
      }
    } catch (err) {
      window.BreezeBridge.toast(err.message || 'Gagal membatalkan timer', 'error');
    }
  }

  function scheduleTempCommit(temp) {
    draftTemp = temp;
    popTempNumber();
    render();
    clearTimeout(commitTimer);
    commitTimer = setTimeout(async () => {
      const value = draftTemp;
      draftTemp = null;
      await sendControl({ targetTemp: value });
    }, 360);
  }

  function bindSlider() {
    const track = $('temp-slider');
    const calcTempFromClientX = (clientX) => {
      const rect = track.getBoundingClientRect();
      const ratio = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
      const raw = MIN_TEMP + ratio * (MAX_TEMP - MIN_TEMP);
      return Math.round(raw * 2) / 2;
    };

    track.addEventListener('pointerdown', (e) => {
      isDragging = true;
      track.classList.add('dragging');
      track.setPointerCapture(e.pointerId);
      draftTemp = calcTempFromClientX(e.clientX);
      render();
    });

    track.addEventListener('pointermove', (e) => {
      if (!isDragging) return;
      const next = calcTempFromClientX(e.clientX);
      if (next !== draftTemp) {
        draftTemp = next;
        render();
      }
    });

    const endDrag = () => {
      if (!isDragging) return;
      isDragging = false;
      track.classList.remove('dragging');
      if (draftTemp !== null) scheduleTempCommit(draftTemp);
    };
    track.addEventListener('pointerup', endDrag);
    track.addEventListener('pointercancel', endDrag);

    track.addEventListener('keydown', (e) => {
      if (!envelope) return;
      const base = draftTemp !== null ? draftTemp : envelope.status.targetTemp;
      if (e.key === 'ArrowRight' || e.key === 'ArrowUp') {
        e.preventDefault();
        scheduleTempCommit(Math.min(MAX_TEMP, base + 0.5));
      } else if (e.key === 'ArrowLeft' || e.key === 'ArrowDown') {
        e.preventDefault();
        scheduleTempCommit(Math.max(MIN_TEMP, base - 0.5));
      }
    });
  }

  // ===== LOWER PANEL NAVIGATION (PERSISTENT TOP STAYS VISIBLE!) =====
  function openLowerSub(pageId) {
    if (!envelope) return;
    if (pageId === 'fan' && envelope.status.power && envelope.status.ecoMode === 'Quiet') return;
    if (activeSubPage === pageId) {
      closeLowerSub();
      return;
    }
    if (pageId === 'timer') {
      timerActionDraft = envelope.status.timerActive
        ? (envelope.status.timerAction || 'off')
        : (envelope.status.power ? 'off' : 'on');
    }
    activeSubPage = pageId;
    renderLowerSub(pageId);
    $('popover-shell').classList.add('sub-open');
    $('lower-sub').setAttribute('aria-hidden', 'false');
    $('sub-body').scrollTop = 0;
  }

  function closeLowerSub() {
    activeSubPage = null;
    $('popover-shell').classList.remove('sub-open');
    $('lower-sub').setAttribute('aria-hidden', 'true');
  }

  function fanBarsHtml(level) {
    let html = '<span class="fan-bars">';
    const heights = [4, 6, 9, 12, 15];
    for (let i = 0; i < 5; i++) {
      const lit = i < level;
      html += `<span class="${lit ? 'lit' : ''}" style="height:${heights[i]}px"></span>`;
    }
    return html + '</span>';
  }

  function makeGridTile(iconHtml, label, subLabel, selected, onClick, extraClass = '') {
    const b = document.createElement('button');
    b.className = `choice-tile ${selected ? 'selected' : ''} ${extraClass}`.trim();
    b.innerHTML = `<span class="c-icon">${iconHtml}</span><span>${label}</span>${subLabel ? `<span class="c-sub">${subLabel}</span>` : ''}`;
    b.onclick = onClick;
    return b;
  }

  function renderLowerSub(pageId) {
    const st = envelope.status;
    const settings = envelope.settings;
    const devices = envelope.devices || [];
    const body = $('sub-body');
    body.innerHTML = '';

    // 01 · MODE OPERASI AC
    if (pageId === 'mode') {
      $('sub-index').textContent = '01';
      $('sub-title').textContent = 'Mode Operasi AC';

      const grid = document.createElement('div');
      grid.className = 'grid-3';
      [
        { id: 'Cool', label: 'Cool', sub: 'Dingin' },
        { id: 'iAutoX', label: 'iAUTO-X', sub: 'Cepat' },
        { id: 'Auto', label: 'Auto', sub: 'Otomatis' },
        { id: 'Dry', label: 'Dry', sub: 'Kering' },
        { id: 'Fan', label: 'Fan', sub: 'Angin' }
      ].forEach((m) => {
        grid.appendChild(makeGridTile(ICONS[m.id], m.label, m.sub, st.mode === m.id, () => sendControl({ mode: m.id })));
      });
      body.appendChild(grid);
      return;
    }

    // 02 · KECEPATAN KIPAS (LEVEL 1–5 ONLY)
    if (pageId === 'fan') {
      $('sub-index').textContent = '02';
      $('sub-title').textContent = 'Kecepatan Kipas';

      const currentLv = Math.max(1, Math.min(5, Number(st.fanSpeed) || 3));
      const grid = document.createElement('div');
      grid.className = 'grid-5';
      [1, 2, 3, 4, 5].forEach((lv) => {
        grid.appendChild(makeGridTile(
          fanBarsHtml(lv),
          `Lv ${lv}`,
          null,
          currentLv === lv,
          () => sendControl({ fanSpeed: lv, ecoMode: 'Auto' }),
          'tall'
        ));
      });
      body.appendChild(grid);

      const statusBar = document.createElement('div');
      statusBar.className = 'fan-status-bar';
      statusBar.innerHTML = `<span><strong>Level ${currentLv}</strong> · ${FAN_DESC[currentLv]}</span><span class="mono">${currentLv}/5</span>`;
      body.appendChild(statusBar);
      return;
    }

    // 03 · ARAH ANGIN (ZERO-SCROLL TABBED VERTIKAL / HORIZONTAL)
    if (pageId === 'swing') {
      $('sub-index').textContent = '03';
      $('sub-title').textContent = 'Arah Angin';

      const tabs = document.createElement('div');
      tabs.className = 'seg-tabs full';
      [
        { id: 'vertical', label: 'Vertikal' },
        { id: 'horizontal', label: 'Horizontal' }
      ].forEach((t) => {
        const btn = document.createElement('button');
        btn.className = `seg-tab ${swingTab === t.id ? 'active' : ''}`;
        btn.textContent = t.label;
        btn.onclick = () => {
          swingTab = t.id;
          renderLowerSub('swing');
        };
        tabs.appendChild(btn);
      });
      body.appendChild(tabs);

      const grid = document.createElement('div');
      grid.className = 'grid-3';

      if (swingTab === 'vertical') {
        [
          { id: 'Auto', label: 'Auto', icon: ICONS.SwingAuto },
          { id: 'Swing', label: 'Ayun', icon: ICONS.SwingV },
          { id: 'Up', label: 'Atas', icon: ICONS.ArrowUp },
          { id: 'UpMid', label: 'Agak Atas', icon: ICONS.ArrowUpRight },
          { id: 'Mid', label: 'Tengah', icon: ICONS.ArrowRight },
          { id: 'Down', label: 'Bawah', icon: ICONS.ArrowDown }
        ].forEach((opt) => {
          grid.appendChild(makeGridTile(opt.icon, opt.label, null, st.swingUD === opt.id, () => sendControl({ swingUD: opt.id })));
        });
      } else {
        [
          { id: 'Auto', label: 'Auto', icon: ICONS.SwingH },
          { id: 'Left', label: 'Kiri', icon: ICONS.ArrowLeft },
          { id: 'LeftMid', label: 'Agak Kiri', icon: ICONS.ArrowDownLeft },
          { id: 'Mid', label: 'Tengah', icon: ICONS.ArrowDown },
          { id: 'RightMid', label: 'Agak Kanan', icon: ICONS.ArrowDownRight },
          { id: 'Right', label: 'Kanan', icon: ICONS.ArrowRight }
        ].forEach((opt) => {
          grid.appendChild(makeGridTile(opt.icon, opt.label, null, st.swingLR === opt.id, () => sendControl({ swingLR: opt.id })));
        });
      }

      body.appendChild(grid);
      return;
    }

    // 04 · TIMER AC (ZERO-SCROLL)
    if (pageId === 'timer') {
      $('sub-index').textContent = '04';
      $('sub-title').textContent = 'Timer AC';

      const toolbar = document.createElement('div');
      toolbar.className = 'sub-toolbar';

      const tabs = document.createElement('div');
      tabs.className = 'seg-tabs';
      [
        { id: 'off', label: 'Matikan' },
        { id: 'on', label: 'Nyalakan' }
      ].forEach((t) => {
        const btn = document.createElement('button');
        btn.className = `seg-tab ${timerActionDraft === t.id ? 'active' : ''}`;
        btn.textContent = t.label;
        btn.onclick = () => {
          timerActionDraft = t.id;
          renderLowerSub('timer');
        };
        tabs.appendChild(btn);
      });
      toolbar.appendChild(tabs);

      if (st.timerActive) {
        const cancelBtn = document.createElement('button');
        cancelBtn.className = 'cancel-pill';
        cancelBtn.textContent = 'Batal';
        cancelBtn.onclick = () => sendCancelTimer();
        toolbar.appendChild(cancelBtn);
      } else {
        const badge = document.createElement('span');
        badge.id = 'timer-live-badge';
        badge.className = 'timer-meta-badge';
        badge.textContent = 'Nonaktif';
        toolbar.appendChild(badge);
      }
      body.appendChild(toolbar);

      const grid = document.createElement('div');
      grid.className = 'grid-4';
      [
        { mins: 30, label: '30 mnt' },
        { mins: 60, label: '1 jam' },
        { mins: 120, label: '2 jam' },
        { mins: 180, label: '3 jam' },
        { mins: 240, label: '4 jam' },
        { mins: 360, label: '6 jam' },
        { mins: 480, label: '8 jam' },
        { mins: 720, label: '12 jam' }
      ].forEach((d) => {
        const isSelected = Boolean(
          st.timerActive &&
          st.timerAction === timerActionDraft &&
          st.timerDurationMinutes === d.mins
        );
        const subText = isSelected && st.timerEndIso
          ? window.BreezeFormat.timerRemaining(st.timerEndIso)
          : (timerActionDraft === 'on' ? 'Auto ON' : 'Auto OFF');
        grid.appendChild(makeGridTile(
          ICONS.Clock,
          d.label,
          subText,
          isSelected,
          () => sendSetTimer(timerActionDraft, d.mins)
        ));
      });
      body.appendChild(grid);
      return;
    }

    // 05 · PRESET CEPAT
    if (pageId === 'preset') {
      $('sub-index').textContent = '05';
      $('sub-title').textContent = 'Preset Cepat';

      const grid = document.createElement('div');
      grid.className = 'grid-2';
      (settings.presets || []).forEach((p) => {
        const selected = st.activePresetId === p.id;
        const iconText = `<span class="mono" style="font-size:13px; font-weight:700;">${p.targetTemp}°</span>`;
        const sub = `${p.ecoMode === 'Quiet' ? 'Quiet' : window.BreezeFormat.fanLabel(p.fanSpeed)} · ${p.aiEco ? 'ECO' : p.mode}`;
        grid.appendChild(makeGridTile(iconText, p.name, sub, selected, async () => {
          const next = await window.BreezeBridge.invoke('applyPreset', { presetId: p.id });
          if (next && next.status) { envelope = next; render(); }
          window.BreezeBridge.toast(`Preset "${p.name}" diterapkan`);
        }));
      });
      body.appendChild(grid);
      return;
    }

    // 06 · PENGATURAN & AKUN
    if (pageId === 'settings') {
      $('sub-index').textContent = '06';
      $('sub-title').textContent = 'Pengaturan & Akun';

      if (st.lastError && !st.demoMode) {
        const errBox = document.createElement('div');
        errBox.className = 'setting-row';
        errBox.style.background = '#fef2f2';
        errBox.style.borderColor = '#fecaca';
        errBox.innerHTML = `<div><div class="label" style="color:#991b1b">Status Koneksi</div><div class="sub" style="color:#b91c1c;user-select:text">${st.lastError}</div></div>`;
        body.appendChild(errBox);
      }

      const loginBtn = document.createElement('button');
      loginBtn.className = 'drawer-btn-primary';
      loginBtn.textContent = st.authenticated ? 'Login Ulang Panasonic ID' : 'Login dengan Panasonic ID';
      loginBtn.onclick = () => window.BreezeBridge.invoke('startLogin');
      body.appendChild(loginBtn);

      if (devices.length > 0) {
        const devRow = document.createElement('div');
        devRow.className = 'setting-row';
        devRow.innerHTML = `<div><div class="label">Unit AC</div></div>`;
        const sel = document.createElement('select');
        sel.className = 'setting-select';
        devices.forEach((d) => {
          const opt = document.createElement('option');
          opt.value = d.guid;
          opt.textContent = `${d.name} (${d.model})`;
          opt.selected = d.guid === st.deviceGuid;
          sel.appendChild(opt);
        });
        sel.onchange = async () => {
          const next = await window.BreezeBridge.invoke('selectDevice', { deviceGuid: sel.value });
          if (next && next.status) { envelope = next; render(); }
        };
        devRow.appendChild(sel);
        body.appendChild(devRow);
      }

      const demoRow = document.createElement('div');
      demoRow.className = 'setting-row';
      demoRow.innerHTML = `<div><div class="label">Mode Demo</div><div class="sub">Simulasi lokal tanpa cloud</div></div>`;
      const demoBtn = document.createElement('button');
      demoBtn.className = `toggle-switch ${settings.demoMode ? 'on' : ''}`;
      demoBtn.onclick = async () => {
        const next = await window.BreezeBridge.invoke('updateSettings', { demoMode: !settings.demoMode });
        if (next && next.status) { envelope = next; render(); }
      };
      demoRow.appendChild(demoBtn);
      body.appendChild(demoRow);

      const startRow = document.createElement('div');
      startRow.className = 'setting-row';
      startRow.innerHTML = `<div><div class="label">Mulai bersama Windows</div><div class="sub">Otomatis di System Tray</div></div>`;
      const startBtn = document.createElement('button');
      startBtn.className = `toggle-switch ${settings.launchAtStartup ? 'on' : ''}`;
      startBtn.onclick = async () => {
        const next = await window.BreezeBridge.invoke('updateSettings', { launchAtStartup: !settings.launchAtStartup });
        if (next && next.status) { envelope = next; render(); }
      };
      startRow.appendChild(startBtn);
      body.appendChild(startRow);

      // Auto-Update row (GitHub Releases)
      const upd = envelope.update || { currentVersion: '1.0.0', status: 'idle' };
      const updRow = document.createElement('div');
      updRow.className = `setting-row update-row ${upd.updateAvailable ? 'has-update' : ''}`;
      const updSub = upd.status === 'downloading'
        ? 'Mengunduh paket update...'
        : upd.status === 'installing'
          ? 'Menerapkan & restart...'
          : upd.updateAvailable
            ? `v${upd.latestVersion} siap diinstal`
            : (upd.message || `Versi v${upd.currentVersion || '1.0.0'}`);
      updRow.innerHTML = `<div><div class="label">Update Breeze <span class="mono" style="font-size:10px;color:var(--text-muted)">v${upd.currentVersion || '1.0.0'}</span></div><div class="sub">${updSub}</div></div>`;

      const updBtn = document.createElement('button');
      const busy = upd.status === 'checking' || upd.status === 'downloading' || upd.status === 'installing';
      updBtn.className = `mini-action-btn ${upd.updateAvailable ? 'primary' : ''}`;
      updBtn.disabled = busy;
      updBtn.textContent = busy
        ? 'Proses...'
        : (upd.updateAvailable ? `Update v${upd.latestVersion}` : 'Cek Update');
      updBtn.onclick = async () => {
        updBtn.disabled = true;
        updBtn.textContent = 'Proses...';
        try {
          const actionName = upd.updateAvailable ? 'installUpdate' : 'checkUpdate';
          const next = await window.BreezeBridge.invoke(actionName);
          if (next && next.status) { envelope = next; render(); }
        } catch (err) {
          window.BreezeBridge.toast(err.message || 'Gagal memeriksa update', 'error');
          render();
        }
      };
      updRow.appendChild(updBtn);
      body.appendChild(updRow);

      if (st.authenticated) {
        const logoutBtn = document.createElement('button');
        logoutBtn.className = 'drawer-btn-danger';
        logoutBtn.textContent = 'Logout dari Panasonic ID';
        logoutBtn.onclick = async () => {
          const next = await window.BreezeBridge.invoke('logout');
          if (next && next.status) { envelope = next; render(); }
        };
        body.appendChild(logoutBtn);
      }
      return;
    }

    // 07 · PERAWATAN & AKSI
    if (pageId === 'more') {
      $('sub-index').textContent = '07';
      $('sub-title').textContent = 'Perawatan & Aksi';

      const grid = document.createElement('div');
      grid.className = 'grid-2';
      grid.appendChild(makeGridTile(ICONS.Sparkle, 'Inside Cleaning', st.insideCleaning ? 'Aktif' : 'Off', st.insideCleaning, async () => {
        await sendControl({ insideCleaning: !st.insideCleaning });
        window.BreezeBridge.toast(st.insideCleaning ? 'Inside Cleaning nonaktif' : 'Inside Cleaning aktif');
      }));
      grid.appendChild(makeGridTile(ICONS.Chart, 'Dashboard', 'Suhu & Energi', false, () => window.BreezeBridge.invoke('openDashboard')));
      body.appendChild(grid);

      const quitBtn = document.createElement('button');
      quitBtn.className = 'drawer-btn-danger';
      quitBtn.textContent = 'Keluar dari Breeze';
      quitBtn.onclick = () => window.BreezeBridge.invoke('quit');
      body.appendChild(quitBtn);
    }
  }

  function bindEvents() {
    $('btn-power').addEventListener('click', () => envelope && sendControl({ power: !envelope.status.power }));
    $('btn-eco').addEventListener('click', () => envelope && sendControl({ aiEco: !envelope.status.aiEco }));
    $('btn-nanoe').addEventListener('click', () => envelope && sendControl({ nanoe: !envelope.status.nanoe }));

    $('btn-temp-down').addEventListener('click', () => {
      if (!envelope) return;
      const base = draftTemp !== null ? draftTemp : envelope.status.targetTemp;
      scheduleTempCommit(Math.max(MIN_TEMP, base - 0.5));
    });

    $('btn-temp-up').addEventListener('click', () => {
      if (!envelope) return;
      const base = draftTemp !== null ? draftTemp : envelope.status.targetTemp;
      scheduleTempCommit(Math.min(MAX_TEMP, base + 0.5));
    });

    $('tile-mode').addEventListener('click', () => openLowerSub('mode'));
    $('tile-fan').addEventListener('click', () => {
      if (!envelope) return;
      if (envelope.status.power && envelope.status.ecoMode === 'Quiet') return;
      openLowerSub('fan');
    });
    $('tile-quiet').addEventListener('click', () => {
      if (!envelope) return;
      sendControl({ ecoMode: envelope.status.ecoMode === 'Quiet' ? 'Auto' : 'Quiet' });
    });
    $('tile-swing').addEventListener('click', () => openLowerSub('swing'));
    $('btn-preset').addEventListener('click', () => openLowerSub('preset'));
    $('btn-timer').addEventListener('click', () => openLowerSub('timer'));
    $('btn-settings').addEventListener('click', () => openLowerSub('settings'));
    $('btn-more').addEventListener('click', () => openLowerSub('more'));
    $('sub-back').addEventListener('click', closeLowerSub);

    $('btn-refresh').addEventListener('click', async () => {
      $('refresh-icon').classList.add('spinning');
      const next = await window.BreezeBridge.invoke('refresh');
      if (next && next.status) { envelope = next; render(); }
      setTimeout(() => $('refresh-icon').classList.remove('spinning'), 350);
    });

    $('btn-dashboard').addEventListener('click', () => window.BreezeBridge.invoke('openDashboard'));
    $('btn-energy-card').addEventListener('click', () => window.BreezeBridge.invoke('openDashboard'));

    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && activeSubPage) closeLowerSub();
    });
  }

  window.BreezeBridge.on('state', (next) => {
    envelope = next;
    if (!isDragging && draftTemp === null) render();
  });

  window.BreezeBridge.on('popoverShown', () => closeLowerSub());

  async function init() {
    buildSliderTicks();
    bindSlider();
    bindEvents();
    envelope = await window.BreezeBridge.invoke('getState');
    render();
  }

  init();
})();
