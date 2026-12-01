// Indonesian locale formatting helpers for Breeze

window.BreezeFormat = {
  number(val, maxDecimals = 2, minDecimals = 0) {
    if (val === null || val === undefined || Number.isNaN(Number(val))) return '—';
    return new Intl.NumberFormat('id-ID', {
      minimumFractionDigits: minDecimals,
      maximumFractionDigits: maxDecimals
    }).format(Number(val));
  },

  kwh(val) {
    if (val === null || val === undefined || Number.isNaN(Number(val))) return '—';
    const n = Number(val);
    return new Intl.NumberFormat('id-ID', {
      minimumFractionDigits: n > 0 && n < 0.01 ? 3 : 0,
      maximumFractionDigits: 3
    }).format(n);
  },

  rupiah(val, withPrefix = true) {
    if (val === null || val === undefined || Number.isNaN(Number(val))) return '—';
    const formatted = new Intl.NumberFormat('id-ID', {
      minimumFractionDigits: 0,
      maximumFractionDigits: 2
    }).format(Number(val));
    return withPrefix ? `Rp${formatted}` : formatted;
  },

  temp(val) {
    if (val === null || val === undefined || Number.isNaN(Number(val))) return '—';
    return new Intl.NumberFormat('id-ID', {
      minimumFractionDigits: 0,
      maximumFractionDigits: 2
    }).format(Number(val));
  },

  parseIndonesianNumber(str) {
    if (typeof str === 'number') return str;
    if (!str) return NaN;
    // "1.699,53" -> 1699.53
    const cleaned = String(str).trim().replace(/\./g, '').replace(',', '.');
    return parseFloat(cleaned);
  },

  shortDate(isoDate) {
    if (!isoDate) return '';
    const [y, m, d] = isoDate.split('-').map(Number);
    const dt = new Date(y, (m || 1) - 1, d || 1);
    return dt.toLocaleDateString('id-ID', { day: 'numeric', month: 'short', year: 'numeric' });
  },

  longDate(isoDate) {
    if (!isoDate) return '';
    const [y, m, d] = isoDate.split('-').map(Number);
    const dt = new Date(y, (m || 1) - 1, d || 1);
    return dt.toLocaleDateString('id-ID', { day: 'numeric', month: 'long', year: 'numeric' });
  },

  monthYear(isoDate) {
    if (!isoDate) return '';
    const [y, m] = isoDate.split('-').map(Number);
    const dt = new Date(y, (m || 1) - 1, 1);
    return dt.toLocaleDateString('id-ID', { month: 'long', year: 'numeric' });
  },

  fanLabel(level) {
    const n = Math.max(1, Math.min(5, Number(level) || 3));
    return `Level ${n}`;
  },

  timerRemaining(endIso) {
    if (!endIso) return '';
    const diffMs = new Date(endIso).getTime() - Date.now();
    if (diffMs <= 0) return '0m';
    const totalSec = Math.ceil(diffMs / 1000);
    const hrs = Math.floor(totalSec / 3600);
    const mins = Math.floor((totalSec % 3600) / 60);
    const secs = totalSec % 60;
    if (hrs > 0) return mins > 0 ? `${hrs}j ${mins}m` : `${hrs} jam`;
    if (mins > 0) return `${mins}m ${String(secs).padStart(2, '0')}d`;
    return `${secs}d`;
  },

  modeLabel(mode) {
    const map = {
      Auto: 'Auto',
      Cool: 'Cool',
      Dry: 'Dry',
      Fan: 'Fan',
      Heat: 'Heat',
      iAutoX: 'iAUTO-X'
    };
    return map[mode] || 'Cool';
  },

  ecoModeLabel(ecoMode) {
    if (ecoMode === 'Quiet') return 'Quiet';
    return 'Normal';
  }
};
