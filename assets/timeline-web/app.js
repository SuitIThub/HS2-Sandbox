(function () {
  'use strict';

  const TOKEN_KEY = 'timelineToken';

  function readStoredToken() {
    try { return localStorage.getItem(TOKEN_KEY) || ''; } catch (_) { return ''; }
  }

  function writeStoredToken(value) {
    if (!value) return;
    try { localStorage.setItem(TOKEN_KEY, value); } catch (_) {}
  }

  function clearStoredToken() {
    try { localStorage.removeItem(TOKEN_KEY); } catch (_) {}
  }

  const urlParams = new URLSearchParams(location.search);
  let token = urlParams.get('token') || readStoredToken();

  if (urlParams.get('token')) {
    writeStoredToken(token);
    urlParams.delete('token');
    const rest = urlParams.toString();
    history.replaceState(null, '', location.pathname + (rest ? '?' + rest : '') + location.hash);
  }

  function authQuery() {
    return token ? '?token=' + encodeURIComponent(token) : '';
  }

  const headers = () => {
    const h = { 'Content-Type': 'application/json' };
    if (token) h['X-Timeline-Token'] = token;
    return h;
  };

  function showTokenGate(message) {
    const gate = document.getElementById('token-gate');
    const badge = document.getElementById('status-badge');
    if (badge) {
      badge.textContent = message || 'Token required';
      badge.classList.remove('ok');
    }
    if (gate) gate.hidden = false;
  }

  function hideTokenGate() {
    const gate = document.getElementById('token-gate');
    if (gate) gate.hidden = true;
  }

  function applyToken(next) {
    token = (next || '').trim();
    if (!token) return;
    writeStoredToken(token);
    hideTokenGate();
    bootApp();
  }

  function handleUnauthorized() {
    clearStoredToken();
    token = '';
    if (sseHandle) {
      try { sseHandle.close(); } catch (_) {}
      sseHandle = null;
    }
    showTokenGate('Token invalid — enter a new one');
    stopLogPoll();
  }

  async function api(path, opts = {}) {
    const suffix = path.includes('?') ? '' : authQuery();
    const res = await fetch(path + suffix, {
      ...opts,
      headers: { ...headers(), ...(opts.headers || {}) },
    });
    if (res.status === 401) {
      handleUnauthorized();
      throw new Error('Unauthorized');
    }
    if (!res.ok) throw new Error(await res.text());
    const ct = res.headers.get('content-type') || '';
    if (ct.includes('application/json')) return res.json();
    return res;
  }

  let state = {
    run: {},
    timeline: { commands: [] },
    timelineError: null,
    dashboard: { cards: [] },
    categories: { categories: [] },
    categoriesError: null,
    studioMode: 'live',
    studioPreset: 'medium',
    studioLiveActive: false,
  };
  let categoriesLoaded = false;

  // ── Tabs ─────────────────────────────────────────────────────────────
  document.querySelectorAll('.tab').forEach(btn => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('.tab').forEach(t => t.classList.remove('active'));
      document.querySelectorAll('.panel').forEach(p => p.classList.remove('active'));
      btn.classList.add('active');
      document.getElementById('panel-' + btn.dataset.tab).classList.add('active');
      onTabVisible(btn.dataset.tab);
    });
  });

  function onTabVisible(tab) {
    const filterBar = document.getElementById('log-filter-bar');
    document.body.classList.toggle('log-tab-active', tab === 'log');
    if (filterBar) filterBar.hidden = tab !== 'log';
    updateChromeLayout();

    if (tab === 'studio') {
      document.body.classList.add('studio-tab-active');
      refreshStudio();
    } else {
      document.body.classList.remove('studio-tab-active');
      stopStudioLive();
    }
    if (tab === 'timeline') {
      document.body.classList.add('timeline-tab-active');
      refreshTimeline();
      requestAnimationFrame(updateChromeLayout);
    } else {
      document.body.classList.remove('timeline-tab-active');
    }
    if (tab === 'variables') refreshVariables();
    if (tab === 'dashboard') refreshDashboard();
    if (tab === 'log') startLogPoll();
    else stopLogPoll();
  }

  function updateChromeLayout() {
    const header = document.getElementById('app-header');
    if (!header) return;
    const h = header.offsetHeight;
    document.documentElement.style.setProperty('--header-h', h + 'px');
    const tlToolbar = document.getElementById('tl-toolbar');
    if (tlToolbar && document.body.classList.contains('timeline-tab-active')) {
      document.documentElement.style.setProperty('--tl-toolbar-h', tlToolbar.offsetHeight + 'px');
    }
    studioLiveViewer?.refresh();
    studioSsViewer?.refresh();
  }

  function updateRunningRowHighlight() {
    const idx = state.run?.runningIndex ?? -1;
    const active = !!(state.run?.isRunning && idx >= 0);
    document.querySelectorAll('#tl-commands .cmd-row').forEach(row => {
      const rowIdx = parseInt(row.dataset.cmdIndex, 10);
      row.classList.toggle('running', active && rowIdx === idx);
    });
  }

  function scrollToRunningCommand() {
    if (!state.run?.autoscroll) return;
    const idx = state.run.runningIndex;
    let row = null;
    if (idx != null && idx >= 0) {
      row = document.querySelector(`#tl-commands .cmd-row[data-cmd-index="${idx}"]`);
    }
    if (!row) row = document.querySelector('#tl-commands .cmd-row.running');
    if (!row) return;
    row.scrollIntoView({ block: 'center', behavior: 'auto' });
  }

  function setStudioViewers(n) {
    api('/api/studio/settings', {
      method: 'PUT',
      body: JSON.stringify({ viewers: n, mode: state.studioMode, preset: state.studioPreset }),
    }).catch(() => {});
  }

  function stopMjpeg() {
    const img = document.getElementById('mjpeg-img');
    if (img) img.removeAttribute('src');
  }

  function startMjpeg() {
    const img = document.getElementById('mjpeg-img');
    if (img) img.src = '/api/studio/mjpeg' + authQuery() + '&t=' + Date.now();
    requestAnimationFrame(() => studioLiveViewer?.refresh());
  }

  function updateStudioLiveControls() {
    const live = state.studioMode === 'live';
    const active = live && state.studioLiveActive;
    const startBtn = document.getElementById('btn-studio-start');
    const stopBtn = document.getElementById('btn-studio-stop');
    const overlay = document.getElementById('studio-live-idle');
    if (startBtn) startBtn.hidden = !live || active;
    if (stopBtn) stopBtn.hidden = !live || !active;
    if (overlay) overlay.hidden = !live || active;
  }

  function startStudioLive() {
    if (state.studioMode !== 'live') return;
    state.studioLiveActive = true;
    setStudioViewers(1);
    startMjpeg();
    updateStudioLiveControls();
    refreshStudioStatus();
  }

  function stopStudioLive() {
    state.studioLiveActive = false;
    setStudioViewers(0);
    stopMjpeg();
    updateStudioLiveControls();
    refreshStudioStatus();
  }

  async function refreshStudioStatus() {
    try {
      const st = await api('/api/studio/status');
      const statusEl = document.getElementById('studio-status');
      if (statusEl) {
        statusEl.textContent =
          `FPS: ${st.fps} | ${st.width}x${st.height} | Capturing: ${st.capturing ? 'yes' : 'no'}`;
      }
    } catch (_) {}
  }

  // ── SSE ──────────────────────────────────────────────────────────────
  let sseHandle = null;

  function connectSse() {
    if (!token) return;
    if (sseHandle) {
      try { sseHandle.close(); } catch (_) {}
      sseHandle = null;
    }
    const es = new EventSource('/api/events' + authQuery());
    sseHandle = es;
    es.addEventListener('display', e => {
      try { state.dashboard = JSON.parse(e.data); renderDashboard(); } catch (_) {}
    });
    es.addEventListener('runState', e => {
      try {
        state.run = JSON.parse(e.data);
        renderTimelineToolbar();
        updateRunningRowHighlight();
        scrollToRunningCommand();
      } catch (_) {}
    });
    es.addEventListener('timelineChanged', e => {
      try {
        state.timeline = JSON.parse(e.data);
        state.timelineError = null;
        const active = document.activeElement;
        const editing = active && active.closest && active.closest('.cmd-fields');
        if (editing) {
          renderTimelineToolbar();
          const nav = document.getElementById('tl-view-nav');
          const count = state.timeline.commandCount ?? (state.timeline.commands || []).length;
          if (nav && state.timeline.inSubView) {
            nav.innerHTML = `<button type="button" id="tl-back">← Back: ${esc(state.timeline.viewTitle)}</button> · <span>${count} commands</span>`;
            const backBtn = document.getElementById('tl-back');
            if (backBtn) {
              backBtn.onclick = async () => {
                await api('/api/timeline/view', { method: 'POST', body: JSON.stringify({ action: 'back' }) });
                refreshTimeline();
              };
            }
          }
        } else {
          renderTimeline();
        }
      } catch (_) {}
    });
    es.addEventListener('variablesChanged', () => {
      if (document.querySelector('.tab.active')?.dataset.tab === 'variables') refreshVariables();
    });
    es.addEventListener('globalsChanged', () => {
      if (document.querySelector('.tab.active')?.dataset.tab === 'variables') refreshVariables();
    });
    es.addEventListener('screenshot:new', e => {
      try {
        if (state.studioMode !== 'screenshot-follow') return;
        if (!document.getElementById('panel-studio')?.classList.contains('active')) return;
        const d = JSON.parse(e.data);
        const img = document.getElementById('ss-latest-img');
        if (img) {
          updateScreenshotStatus(false);
          window.setTimeout(() => {
            img.src = d.url + authQuery().replace('?', d.url.includes('?') ? '&' : '?');
          }, 80);
        }
      } catch (_) {}
    });
    es.onerror = () => {
      document.getElementById('status-badge').textContent = 'Reconnecting…';
      document.getElementById('status-badge').classList.remove('ok');
      es.close();
      setTimeout(connectSse, 2000);
    };
    es.onopen = () => {
      document.getElementById('status-badge').textContent = 'Connected';
      document.getElementById('status-badge').classList.add('ok');
    };
  }

  // ── Dashboard ────────────────────────────────────────────────────────
  async function refreshDashboard() {
    try {
      state.dashboard = await api('/api/dashboard');
      renderDashboard();
    } catch (e) { console.warn(e); }
  }

  function renderDashboard() {
    const el = document.getElementById('panel-dashboard');
    const cards = state.dashboard.cards || [];
    if (!cards.length) {
      el.innerHTML = '<p class="hint">No display windows open. Run the timeline with Display commands.</p>';
      return;
    }
    el.innerHTML = '<div class="card-grid">' + cards.map(c =>
      `<div class="display-card"><div class="label">${esc(c.label || c.name)}</div><div class="value">${esc(c.value)}</div></div>`
    ).join('') + '</div>';
  }

  // ── Studio ───────────────────────────────────────────────────────────
  let studioLiveViewer = null;
  let studioSsViewer = null;

  function getActiveStudioViewer() {
    return state.studioMode === 'live' ? studioLiveViewer : studioSsViewer;
  }

  function updateStudioZoomLabel() {
    const label = document.getElementById('studio-zoom-label');
    const v = getActiveStudioViewer();
    if (label && v) label.textContent = Math.round(v.getZoom() * 100) + '%';
  }

  /** Fit-to-height viewer: fills viewport vertically; pan horizontally when wider; pinch/button zoom. */
  function createStudioImageViewer(viewport, img) {
    const stage = viewport.querySelector('.studio-stage');
    let zoom = 1;
    let panX = 0;
    let naturalW = 0;
    let naturalH = 0;
    const MIN_ZOOM = 1;
    const MAX_ZOOM = 4;
    const ZOOM_STEP = 0.25;

    function viewportSize() {
      return { w: viewport.clientWidth, h: viewport.clientHeight };
    }

    function baseSize() {
      if (!naturalW || !naturalH) return { w: 0, h: 0 };
      const vh = viewportSize().h;
      const fitScale = vh / naturalH;
      return { w: naturalW * fitScale, h: vh };
    }

    function displaySize() {
      const b = baseSize();
      return { w: b.w * zoom, h: b.h * zoom };
    }

    function clampPan() {
      const vw = viewportSize().w;
      const dw = displaySize().w;
      if (dw <= vw) panX = (vw - dw) / 2;
      else {
        const minPan = vw - dw;
        panX = Math.max(minPan, Math.min(0, panX));
      }
    }

    function applyTransform() {
      const d = displaySize();
      if (d.w > 0 && d.h > 0) {
        img.style.width = d.w + 'px';
        img.style.height = d.h + 'px';
      }
      stage.style.transform = `translate(${panX}px, 0)`;
    }

    function onImageMetrics() {
      const nw = img.naturalWidth;
      const nh = img.naturalHeight;
      if (!nw || !nh) return;
      if (nw !== naturalW || nh !== naturalH) {
        naturalW = nw;
        naturalH = nh;
        clampPan();
      }
      applyTransform();
    }

    function setZoom(next, pivotViewportX) {
      const prev = zoom;
      zoom = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, next));
      if (pivotViewportX != null && prev !== zoom && prev > 0) {
        const ratio = zoom / prev;
        panX = pivotViewportX - (pivotViewportX - panX) * ratio;
      }
      clampPan();
      applyTransform();
      updateStudioZoomLabel();
    }

    function zoomIn() { setZoom(zoom + ZOOM_STEP); }
    function zoomOut() { setZoom(zoom - ZOOM_STEP); }
    function zoomReset() {
      zoom = 1;
      panX = 0;
      clampPan();
      applyTransform();
      updateStudioZoomLabel();
    }

    function canPan() {
      return displaySize().w > viewportSize().w + 0.5 || zoom > MIN_ZOOM + 0.01;
    }

    // Pointer drag (mouse + touch single-finger via pointer events where supported)
    let drag = null;
    viewport.addEventListener('pointerdown', e => {
      if (e.pointerType === 'touch') return;
      if (e.button !== 0 && e.pointerType === 'mouse') return;
      if (!canPan()) return;
      drag = { startX: e.clientX, startPan: panX, id: e.pointerId };
      viewport.classList.add('is-panning');
      viewport.setPointerCapture(e.pointerId);
    });
    viewport.addEventListener('pointermove', e => {
      if (!drag || drag.id !== e.pointerId) return;
      panX = drag.startPan + (e.clientX - drag.startX);
      clampPan();
      applyTransform();
    });
    function endDrag(e) {
      if (!drag || drag.id !== e.pointerId) return;
      drag = null;
      viewport.classList.remove('is-panning');
      try { viewport.releasePointerCapture(e.pointerId); } catch (_) {}
    }
    viewport.addEventListener('pointerup', endDrag);
    viewport.addEventListener('pointercancel', endDrag);

    // Touch: pinch-zoom + horizontal pan (passive:false for preventDefault)
    let touchPan = null;
    let touchPinch = null;

    viewport.addEventListener('touchstart', e => {
      if (e.touches.length === 2) {
        touchPan = null;
        const t0 = e.touches[0];
        const t1 = e.touches[1];
        const dist = Math.hypot(t1.clientX - t0.clientX, t1.clientY - t0.clientY);
        const midX = (t0.clientX + t1.clientX) / 2;
        const rect = viewport.getBoundingClientRect();
        touchPinch = { dist, zoom, panX, pivotX: midX - rect.left };
        e.preventDefault();
      } else if (e.touches.length === 1 && canPan()) {
        touchPinch = null;
        touchPan = { x: e.touches[0].clientX, panX };
      }
    }, { passive: false });

    viewport.addEventListener('touchmove', e => {
      if (e.touches.length === 2 && touchPinch) {
        const t0 = e.touches[0];
        const t1 = e.touches[1];
        const dist = Math.hypot(t1.clientX - t0.clientX, t1.clientY - t0.clientY);
        const midX = (t0.clientX + t1.clientX) / 2;
        const rect = viewport.getBoundingClientRect();
        const pivotX = midX - rect.left;
        const scale = dist / touchPinch.dist;
        setZoom(touchPinch.zoom * scale, pivotX);
        e.preventDefault();
      } else if (e.touches.length === 1 && touchPan) {
        panX = touchPan.panX + (e.touches[0].clientX - touchPan.x);
        clampPan();
        applyTransform();
        e.preventDefault();
      }
    }, { passive: false });

    viewport.addEventListener('touchend', () => {
      touchPan = null;
      touchPinch = null;
    });

    img.addEventListener('load', onImageMetrics);
    new ResizeObserver(() => {
      clampPan();
      applyTransform();
    }).observe(viewport);

    return {
      zoomIn,
      zoomOut,
      zoomReset,
      getZoom: () => zoom,
      refresh: onImageMetrics,
    };
  }

  async function refreshStudio() {
    const panel = document.getElementById('panel-studio');
    if (!panel.dataset.built) {
      panel.dataset.built = '1';
      panel.innerHTML = `
        <div class="toolbar" id="studio-toolbar">
          <label><input type="radio" name="studioMode" value="live" checked> Live</label>
          <label><input type="radio" name="studioMode" value="screenshot-follow"> Screenshot-Follow</label>
          <select id="studio-preset"><option value="low">Low</option><option value="medium" selected>Medium</option><option value="high">High</option></select>
          <button type="button" id="btn-studio-start" class="primary">Start</button>
          <button type="button" id="btn-studio-stop" class="danger" hidden>Stop</button>
          <button type="button" id="btn-snapshot">Snapshot</button>
          <span class="studio-zoom-controls" id="studio-zoom-controls">
            <button type="button" id="studio-zoom-out" title="Zoom out">−</button>
            <span class="studio-zoom-label" id="studio-zoom-label">100%</span>
            <button type="button" id="studio-zoom-in" title="Zoom in">+</button>
            <button type="button" id="studio-zoom-reset" title="Fit to screen">Fit</button>
          </span>
          <span id="studio-ss-status" class="studio-ss-status" hidden>Waiting for screenshot…</span>
          <span id="studio-status" class="hint studio-status-inline"></span>
        </div>
        <div id="studio-live-wrap" class="studio-view">
          <div id="studio-live-idle" class="studio-live-idle">
            <p>Live stream is off</p>
            <button type="button" id="btn-studio-start-overlay" class="primary">Start stream</button>
          </div>
          <div class="studio-viewport" id="studio-live-viewport">
            <div class="studio-stage"><img id="mjpeg-img" alt="Live" draggable="false" /></div>
          </div>
        </div>
        <div id="studio-ss-wrap" class="studio-view" style="display:none">
          <div class="studio-viewport" id="studio-ss-viewport">
            <div class="studio-stage"><img id="ss-latest-img" alt="Screenshot" draggable="false" /></div>
          </div>
        </div>`;
      panel.querySelectorAll('input[name=studioMode]').forEach(r => {
        r.addEventListener('change', () => {
          state.studioMode = r.value;
          if (state.studioMode !== 'live' && state.studioLiveActive) stopStudioLive();
          applyStudioMode();
        });
      });
      document.getElementById('studio-preset').addEventListener('change', e => {
        state.studioPreset = e.target.value;
        api('/api/studio/settings', {
          method: 'PUT',
          body: JSON.stringify({
            mode: state.studioMode,
            preset: state.studioPreset,
            viewers: state.studioLiveActive && state.studioMode === 'live' ? 1 : 0,
          }),
        });
        if (state.studioMode === 'live' && state.studioLiveActive) startMjpeg();
      });
      document.getElementById('btn-studio-start')?.addEventListener('click', startStudioLive);
      document.getElementById('btn-studio-start-overlay')?.addEventListener('click', startStudioLive);
      document.getElementById('btn-studio-stop')?.addEventListener('click', stopStudioLive);
      document.getElementById('btn-snapshot').addEventListener('click', () => {
        if (state.studioMode === 'screenshot-follow') {
          const ssImg = document.getElementById('ss-latest-img');
          if (ssImg) ssImg.src = '/api/studio/screenshot-latest' + authQuery() + '&t=' + Date.now();
          return;
        }
        const img = document.getElementById('mjpeg-img');
        if (!img) return;
        img.src = '/api/studio/snapshot.jpg' + authQuery() + '&t=' + Date.now();
        window.setTimeout(() => {
          if (state.studioMode === 'live' && state.studioLiveActive) startMjpeg();
        }, 4000);
      });
      const ssImg = document.getElementById('ss-latest-img');
      if (ssImg) {
        ssImg.addEventListener('load', () => {
          updateScreenshotStatus(false);
          studioSsViewer?.refresh();
        });
        ssImg.addEventListener('error', () => updateScreenshotStatus(true));
      }
      const liveVp = document.getElementById('studio-live-viewport');
      const liveImg = document.getElementById('mjpeg-img');
      if (liveVp && liveImg) studioLiveViewer = createStudioImageViewer(liveVp, liveImg);
      const ssVp = document.getElementById('studio-ss-viewport');
      if (ssVp && ssImg) studioSsViewer = createStudioImageViewer(ssVp, ssImg);
      document.getElementById('studio-zoom-in')?.addEventListener('click', () => getActiveStudioViewer()?.zoomIn());
      document.getElementById('studio-zoom-out')?.addEventListener('click', () => getActiveStudioViewer()?.zoomOut());
      document.getElementById('studio-zoom-reset')?.addEventListener('click', () => getActiveStudioViewer()?.zoomReset());
    }
    updateStudioZoomLabel();
    updateStudioLiveControls();
    applyStudioMode();
    refreshStudioStatus();
  }

  function updateScreenshotStatus(waiting) {
    const status = document.getElementById('studio-ss-status');
    if (!status) return;
    if (state.studioMode !== 'screenshot-follow') {
      status.hidden = true;
      return;
    }
    status.hidden = !waiting;
  }

  function applyStudioMode() {
    const live = state.studioMode === 'live';
    document.getElementById('studio-live-wrap').style.display = live ? 'flex' : 'none';
    document.getElementById('studio-ss-wrap').style.display = live ? 'none' : 'flex';
    api('/api/studio/settings', {
      method: 'PUT',
      body: JSON.stringify({
        mode: state.studioMode,
        preset: state.studioPreset,
        viewers: state.studioLiveActive && live ? 1 : 0,
      }),
    }).catch(() => {});
    if (live) {
      updateScreenshotStatus(false);
      if (state.studioLiveActive) startMjpeg();
      else stopMjpeg();
      requestAnimationFrame(() => studioLiveViewer?.refresh());
    } else {
      const img = document.getElementById('ss-latest-img');
      if (img) {
        updateScreenshotStatus(true);
        img.src = '/api/studio/screenshot-latest' + authQuery() + '&t=' + Date.now();
      }
      requestAnimationFrame(() => studioSsViewer?.refresh());
    }
    updateStudioZoomLabel();
    updateStudioLiveControls();
  }

  // ── Timeline ─────────────────────────────────────────────────────────
  async function ensureCategories() {
    if (categoriesLoaded && state.categories?.categories?.length) return true;
    try {
      state.categories = await api('/api/meta/categories');
      state.categoriesError = null;
      categoriesLoaded = true;
      return true;
    } catch (e) {
      state.categoriesError = e.message;
      console.warn('categories', e);
      return false;
    }
  }

  async function refreshTimeline() {
    const timelinePromise = api('/api/timeline').then(tl => {
      state.timeline = tl;
      state.timelineError = tl.error || null;
    }).catch(e => {
      state.timelineError = e.message;
      console.warn('timeline', e);
    });

    const runPromise = api('/api/timeline/run').then(r => { state.run = r; }).catch(() => {});

    await Promise.all([timelinePromise, runPromise, ensureCategories()]);
    renderTimeline();
  }

  async function postRun(body) {
    state.run = await api('/api/timeline/run', { method: 'POST', body: JSON.stringify(body) });
    renderTimelineToolbar();
    setTimeout(refreshTimeline, 300);
  }

  function renderTimelineToolbar() {
    const tb = document.getElementById('tl-toolbar');
    if (!tb) return;
    const r = state.run;
    tb.querySelectorAll('[data-run]').forEach(b => {
      const a = b.dataset.run;
      if (a === 'start') b.disabled = r.isRunning || !state.timeline.canStart;
      else if (a === 'stop') b.disabled = !r.isRunning;
      else if (a === 'pause') b.disabled = !r.isRunning || r.isPaused;
      else if (a === 'resume') b.disabled = !r.isRunning || !r.isPaused;
    });
    tb.querySelector('[data-elapsed]').textContent =
      r.elapsedSeconds >= 0 ? r.elapsedSeconds.toFixed(2) + 's' : '';
    ['autoscroll', 'debug', 'crosses'].forEach(k => {
      const t = tb.querySelector(`[data-toggle="${k}"]`);
      if (t) t.classList.toggle('primary', !!r[k]);
    });
    const pend = r.pending || {};
    tb.querySelectorAll('[data-pending]').forEach(b => {
      b.style.display = pend[b.dataset.pending] ? '' : 'none';
    });
    if (r.autoscroll) scrollToRunningCommand();
  }

  function renderTimeline() {
    const panel = document.getElementById('panel-timeline');
    if (!panel.dataset.built) {
      panel.dataset.built = '1';
      panel.innerHTML = `
        <div id="tl-toolbar" class="toolbar tl-toolbar"></div>
        <div id="tl-load-error" class="tl-load-error" hidden></div>
        <details class="tl-add-panel" id="tl-add-panel" open>
          <summary>Add command</summary>
          <div class="category-bar" id="tl-categories"></div>
        </details>
        <div id="tl-view-nav" class="hint"></div>
        <div id="tl-commands" class="cmd-list"></div>`;
      const tb = document.getElementById('tl-toolbar');
      tb.innerHTML = `
        <button type="button" data-run="start" class="primary">Start</button>
        <button type="button" data-run="stop" class="danger">Stop</button>
        <button type="button" data-run="pause">Pause</button>
        <button type="button" data-run="resume">Resume</button>
        <span data-elapsed class="tl-elapsed"></span>
        <button type="button" data-toggle="autoscroll" data-key="autoscroll">Autoscroll</button>
        <button type="button" data-toggle="debug" data-key="debug">Debug</button>
        <button type="button" data-toggle="crosses" data-key="crosses">Crosses</button>
        <button type="button" data-pending="confirm" data-pend="confirm">Confirm</button>
        <button type="button" data-pending="resolve" data-pend="resolve">Resolve</button>
        <button type="button" data-pending="retry" data-pend="retry">Retry</button>
        <button type="button" data-pending="screenshotContinue" data-pend="screenshotContinue">Continue</button>`;
      tb.querySelector('[data-run=start]').onclick = () => postRun({ action: 'start' });
      tb.querySelector('[data-run=stop]').onclick = () => postRun({ action: 'stop' });
      tb.querySelector('[data-run=pause]').onclick = () => postRun({ action: 'pause' });
      tb.querySelector('[data-run=resume]').onclick = () => postRun({ action: 'resume' });
      tb.querySelectorAll('[data-toggle]').forEach(b => {
        b.onclick = () => postRun({ action: 'toggle', key: b.dataset.key });
      });
      tb.querySelectorAll('[data-pend]').forEach(b => {
        b.onclick = () => api('/api/timeline/pending', { method: 'POST', body: JSON.stringify({ action: b.dataset.pend }) });
      });
    }

    renderTimelineToolbar();
    renderCategoryBar();

    const errEl = document.getElementById('tl-load-error');
    if (errEl) {
      if (state.timelineError) {
        errEl.hidden = false;
        errEl.textContent = 'Timeline load failed: ' + state.timelineError;
      } else {
        errEl.hidden = true;
        errEl.textContent = '';
      }
    }

    const nav = document.getElementById('tl-view-nav');
    const count = state.timeline.commandCount ?? (state.timeline.commands || []).length;
    let navHtml = '';
    if (state.timeline.inSubView) {
      navHtml = `<button type="button" id="tl-back">← Back: ${esc(state.timeline.viewTitle)}</button>`;
    }
    if (count > 0) {
      navHtml += (navHtml ? ' · ' : '') + `<span>${count} command${count === 1 ? '' : 's'}</span>`;
    }
    nav.innerHTML = navHtml;
    const backBtn = document.getElementById('tl-back');
    if (backBtn) {
      backBtn.onclick = async () => {
        await api('/api/timeline/view', { method: 'POST', body: JSON.stringify({ action: 'back' }) });
        refreshTimeline();
      };
    }

    const list = document.getElementById('tl-commands');
    const cmds = state.timeline.commands || [];
    if (!cmds.length && !state.timelineError) {
      list.innerHTML = '<p class="hint">No commands in this view.</p>';
    } else if (!cmds.length && state.timelineError) {
      list.innerHTML = '<p class="hint">Could not load commands.</p>';
    } else {
      list.innerHTML = cmds.map((c, i) => renderCmdRow(c, i)).join('');
      bindCmdEvents(list);
    }
    updateChromeLayout();
    scrollToRunningCommand();
  }

  function renderCategoryBar() {
    const catBar = document.getElementById('tl-categories');
    if (!catBar) return;
    const cats = state.categories?.categories || [];
    if (!cats.length) {
      catBar.innerHTML = state.categoriesError
        ? `<span class="hint">Add commands unavailable (${esc(state.categoriesError)})</span>`
        : '<span class="hint">Loading categories…</span>';
      return;
    }

    catBar.innerHTML = '';
    const sel = document.createElement('select');
    sel.className = 'tl-cat-select';
    cats.forEach((c, i) => {
      const o = document.createElement('option');
      o.value = String(i);
      o.textContent = c.name;
      sel.appendChild(o);
    });
    catBar.appendChild(sel);

    const addBar = document.createElement('div');
    addBar.className = 'tl-add-buttons';
    addBar.id = 'tl-add-buttons';
    catBar.appendChild(addBar);

    const renderButtons = () => {
      const cat = cats[+sel.value];
      if (!cat) {
        addBar.innerHTML = '';
        return;
      }
      addBar.innerHTML = (cat.buttons || []).map(t =>
        `<button type="button" class="tl-add-btn" data-type="${esc(t)}">${esc(t)}</button>`
      ).join('');
      addBar.querySelectorAll('button').forEach(b => {
        b.onclick = async () => {
          await api('/api/timeline/commands', { method: 'POST', body: JSON.stringify({ typeId: b.dataset.type }) });
          refreshTimeline();
        };
      });
    };
    sel.addEventListener('change', renderButtons);
    renderButtons();
  }

  function renderCmdRow(c, i) {
    const cls = ['cmd-row'];
    if (c.error) cls.push('invalid');
    if (c.running) cls.push('running');
    const idx = c.index != null ? c.index : i;
    const fields = c.fields || [];
    const fieldsHtml = fields.map(f => renderField(idx, f)).join('');
    const subBtn = c.subCount != null
      ? `<button type="button" class="cmd-btn-sub" data-open-sub="${idx}" title="${esc(c.subTitle || '')}">Sub (${c.subCount})</button>` : '';
    return `<div class="${cls.join(' ')}" data-cmd-index="${idx}">
      <div class="cmd-row-head">
        <label class="cmd-en-wrap"><input type="checkbox" data-idx="${idx}" data-en ${c.enabled ? 'checked' : ''} /></label>
        <span class="cmd-idx">${idx + 1}</span>
        <div class="cmd-ops">
          <button type="button" class="cmd-btn-icon" data-from="${idx}" title="Start here">▶</button>
          <button type="button" class="cmd-btn-icon" data-up="${idx}" title="Move up">▲</button>
          <button type="button" class="cmd-btn-icon" data-down="${idx}" title="Move down">▼</button>
        </div>
        <span class="cmd-label" title="${esc(c.typeId || '')}">${esc(c.label || c.typeId)}</span>
        <div class="cmd-actions">
          ${subBtn}
          <button type="button" class="cmd-btn-icon" data-dup="${idx}" title="Duplicate">Dup</button>
          <button type="button" class="cmd-btn-icon cmd-btn-del" data-del="${idx}" title="Delete">×</button>
        </div>
      </div>
      ${fieldsHtml ? `<div class="cmd-fields">${fieldsHtml}</div>` : ''}
      ${c.error ? `<div class="cmd-error">${esc(c.error)}</div>` : ''}
    </div>`;
  }

  function renderField(cmdIndex, f) {
    const dataAttr = `data-field="${cmdIndex}:${f.id}"`;
    const hint = f.hint ? ` title="${esc(f.hint)}"` : '';
    const label = esc(f.label || f.id);

    if (f.kind === 'toggle') {
      return `<label class="cmd-field cmd-field-inline"${hint}><input type="checkbox" ${dataAttr} ${f.value === 'true' ? 'checked' : ''}/><span>${label}</span></label>`;
    }
    if (f.kind === 'cycle' || f.kind === 'dropdown') {
      const opts = (f.options || []).map((o, oi) =>
        `<option value="${oi}" ${+f.value === oi ? 'selected' : ''}>${esc(o)}</option>`
      ).join('');
      return `<label class="cmd-field"${hint}><span>${label}</span><select ${dataAttr}>${opts}</select></label>`;
    }
    if (f.kind === 'readonly') {
      return `<label class="cmd-field cmd-field-readonly"${hint}><span>${label}</span><span class="cmd-readonly-val">${esc(f.value)}</span></label>`;
    }
    if (f.kind === 'button') {
      return `<span class="cmd-field cmd-field-readonly cmd-field-hint"${hint} title="${esc(f.hint || f.value || '')}"><span>${label}</span><span class="cmd-readonly-val">${esc(f.value || f.hint || '')}</span></span>`;
    }
    if (f.kind === 'payload' || f.kind === 'textarea') {
      return `<label class="cmd-field cmd-field-wide"${hint}><span>${label}</span><textarea rows="2" ${dataAttr}>${esc(f.value || '')}</textarea></label>`;
    }
    const valLen = (f.value || '').length;
    const inline = valLen <= 24 && label.length <= 8;
    return `<label class="cmd-field${inline ? ' cmd-field-inline' : ''}${valLen > 40 ? ' cmd-field-wide' : ''}"${hint}><span>${label}</span><input type="text" ${dataAttr} value="${esc(f.value || '')}" /></label>`;
  }

  function bindCmdEvents(list) {
    list.querySelectorAll('[data-en]').forEach(el => {
      el.onchange = () => patchCmd(+el.dataset.idx, { enabled: el.checked });
    });
    list.querySelectorAll('[data-from]').forEach(el => {
      el.onclick = () => postRun({ action: 'start', fromIndex: +el.dataset.from });
    });
    list.querySelectorAll('[data-up]').forEach(el => {
      el.onclick = () => patchCmd(+el.dataset.up, { move: 'up' });
    });
    list.querySelectorAll('[data-down]').forEach(el => {
      el.onclick = () => patchCmd(+el.dataset.down, { move: 'down' });
    });
    list.querySelectorAll('[data-dup]').forEach(el => {
      el.onclick = () => patchCmd(+el.dataset.dup, { duplicate: true });
    });
    list.querySelectorAll('[data-del]').forEach(el => {
      el.onclick = () => api('/api/timeline/commands/' + el.dataset.del, { method: 'DELETE' }).then(refreshTimeline);
    });
    list.querySelectorAll('[data-open-sub]').forEach(el => {
      el.onclick = async () => {
        await api('/api/timeline/view', { method: 'POST', body: JSON.stringify({ action: 'open', index: +el.dataset.openSub }) });
        refreshTimeline();
      };
    });
    list.querySelectorAll('[data-field]').forEach(el => {
      const save = () => {
        const [idx, fid] = el.dataset.field.split(':');
        const val = el.type === 'checkbox' ? (el.checked ? 'true' : 'false') : el.value;
        api('/api/timeline/commands/' + idx + '/fields', {
          method: 'PATCH',
          body: JSON.stringify({ fieldId: fid, value: val }),
        }).then(refreshTimeline);
      };
      if (el.tagName === 'TEXTAREA' || (el.tagName === 'INPUT' && el.type === 'text')) {
        el.addEventListener('change', save);
        el.addEventListener('blur', save);
      } else {
        el.addEventListener('change', save);
      }
    });
  }

  async function patchCmd(index, body) {
    await api('/api/timeline/commands/' + index, { method: 'PATCH', body: JSON.stringify(body) });
    refreshTimeline();
  }

  // ── Variables ────────────────────────────────────────────────────────
  async function refreshVariables() {
    try {
      const [vars, globals] = await Promise.all([
        api('/api/variables'),
        api('/api/globals'),
      ]);
      renderVariables(vars, globals);
    } catch (e) { console.warn(e); }
  }

  function renderVariables(vars, globals) {
    const panel = document.getElementById('panel-variables');
    panel.innerHTML = `
      <h3>Timeline variables (${esc(vars.scope)})</h3>
      ${varTable(vars.variables, 'variables')}
      <div class="toolbar">
        <input id="new-var-name" placeholder="Name" />
        <select id="new-var-type"><option>string</option><option>int</option><option>bool</option><option>list</option><option>dict</option></select>
        <textarea id="new-var-val" class="var-new-val" rows="2" placeholder="Value"></textarea>
        <button id="add-var">Add</button>
      </div>
      <h3>Global variables</h3>
      ${varTable(globals.variables, 'globals')}
      <div class="toolbar">
        <input id="new-g-name" placeholder="Name" />
        <select id="new-g-type"><option>string</option><option>int</option><option>bool</option><option>list</option><option>dict</option></select>
        <textarea id="new-g-val" class="var-new-val" rows="2" placeholder="Value"></textarea>
        <button id="add-g">Add global</button>
      </div>`;

    bindVarTable(panel, 'variables');
    bindVarTable(panel, 'globals');

    document.getElementById('add-var').onclick = async () => {
      await api('/api/variables', {
        method: 'PUT',
        body: JSON.stringify({
          action: 'add',
          name: document.getElementById('new-var-name').value,
          type: document.getElementById('new-var-type').value,
          value: document.getElementById('new-var-val').value,
        }),
      });
      refreshVariables();
    };
    document.getElementById('add-g').onclick = async () => {
      await api('/api/globals', {
        method: 'PUT',
        body: JSON.stringify({
          action: 'add',
          name: document.getElementById('new-g-name').value,
          type: document.getElementById('new-g-type').value,
          value: document.getElementById('new-g-val').value,
        }),
      });
      refreshVariables();
    };
  }

  function varTable(rows, scope) {
    if (!rows || !rows.length) return '<p class="hint">No variables.</p>';
    return `<table class="var-table" data-scope="${scope}"><thead><tr><th>Name</th><th>Type</th><th>Value</th><th></th></tr></thead><tbody>` +
      rows.map(r => `<tr data-name="${esc(r.name)}">
        <td>${esc(r.name)}</td>
        <td>${esc(r.type)}</td>
        <td>${varValueCell(r)}</td>
        <td><button type="button" class="var-del" data-name="${esc(r.name)}">X</button></td>
      </tr>`).join('') +
      `</tbody></table>`;
  }

  function varValueCell(r) {
    const name = esc(r.name);
    const type = esc(r.type);
    if (r.type === 'list' || r.type === 'dict') {
      return selectableEditor(r);
    }
    if (r.type === 'bool') {
      const isTrue = r.value === 'True' || r.value === 'true';
      return `<select class="var-val" data-name="${name}" data-type="${type}">
        <option value="true"${isTrue ? ' selected' : ''}>true</option>
        <option value="false"${!isTrue ? ' selected' : ''}>false</option>
      </select>`;
    }
    return `<input class="var-val" data-name="${name}" data-type="${type}" value="${esc(r.value)}" />`;
  }

  function parseSelectableLine(raw, isDict) {
    const t = String(raw || '').trim();
    if (!t) return null;
    let enabled = true;
    let rest = t;
    if (/^\[x\]/i.test(t)) { enabled = true; rest = t.slice(3).trim(); }
    else if (t.startsWith('[ ]') || t.startsWith('[]')) {
      enabled = false;
      rest = t.slice(t.startsWith('[ ]') ? 3 : 2).trim();
    }
    if (!rest) return null;
    if (isDict) {
      const eq = rest.indexOf('=');
      if (eq < 0) return null;
      return { enabled, key: rest.slice(0, eq).trim(), value: rest.slice(eq + 1) };
    }
    return { enabled, value: rest };
  }

  function selectableRowHtml(isDict, row) {
    const checked = row && row.enabled === false ? '' : ' checked';
    if (isDict) {
      return `<div class="var-sel-row">
        <input type="checkbox"${checked} title="Used by the timeline" />
        <input class="var-sel-key" type="text" value="${esc(row && row.key || '')}" placeholder="key" />
        <span class="var-sel-eq">=</span>
        <input class="var-sel-val" type="text" value="${esc(row && row.value || '')}" placeholder="value" />
        <button type="button" class="var-sel-del" title="Remove">X</button>
      </div>`;
    }
    return `<div class="var-sel-row">
      <input type="checkbox"${checked} title="Used by the timeline" />
      <input class="var-sel-val" type="text" value="${esc(row && row.value || '')}" placeholder="item" />
      <button type="button" class="var-sel-del" title="Remove">X</button>
    </div>`;
  }

  function selectableEditor(r) {
    const isDict = r.type === 'dict';
    const rows = String(r.editText || '').split(/\r?\n/).map(line => parseSelectableLine(line, isDict)).filter(Boolean);
    const body = rows.map(row => selectableRowHtml(isDict, row)).join('');
    return `<div class="var-sel" data-name="${esc(r.name)}" data-type="${esc(r.type)}">
      ${body}
      <button type="button" class="var-sel-add">Add</button>
    </div>`;
  }

  function serializeSelectable(el) {
    const isDict = el.dataset.type === 'dict';
    return [...el.querySelectorAll('.var-sel-row')].map(row => {
      const on = row.querySelector('input[type="checkbox"]').checked;
      const prefix = on ? '[x] ' : '[ ] ';
      if (isDict) {
        const key = (row.querySelector('.var-sel-key')?.value || '').trim();
        if (!key) return '';
        return prefix + key + '=' + (row.querySelector('.var-sel-val')?.value || '');
      }
      const val = (row.querySelector('.var-sel-val')?.value || '').trim();
      if (!val) return '';
      return prefix + val;
    }).filter(Boolean).join('\n');
  }

  function saveVariable(apiPath, el) {
    return api(apiPath, {
      method: 'PUT',
      body: JSON.stringify({
        action: 'set',
        name: el.dataset.name,
        type: el.dataset.type,
        value: el.value,
      }),
    });
  }

  function bindVarTable(panel, scope) {
    const apiPath = scope === 'globals' ? '/api/globals' : '/api/variables';
    panel.querySelectorAll(`table[data-scope="${scope}"] .var-val`).forEach(el => {
      const save = () => saveVariable(apiPath, el).catch(e => console.warn(e));
      if (el.tagName === 'TEXTAREA') {
        el.addEventListener('blur', save);
      } else {
        el.addEventListener('change', save);
      }
    });
    panel.querySelectorAll(`table[data-scope="${scope}"] .var-sel`).forEach(el => {
      const save = () => api(apiPath, {
        method: 'PUT',
        body: JSON.stringify({
          action: 'set',
          name: el.dataset.name,
          type: el.dataset.type,
          value: serializeSelectable(el),
        }),
      }).catch(e => console.warn(e));
      el.addEventListener('change', save);
      el.addEventListener('focusout', save);
      el.querySelectorAll('.var-sel-add').forEach(btn => {
        btn.onclick = () => {
          btn.insertAdjacentHTML('beforebegin', selectableRowHtml(el.dataset.type === 'dict', { enabled: true, key: '', value: '' }));
        };
      });
      el.addEventListener('click', ev => {
        const del = ev.target.closest('.var-sel-del');
        if (!del) return;
        const row = del.closest('.var-sel-row');
        if (row) row.remove();
        save();
      });
    });
    panel.querySelectorAll(`table[data-scope="${scope}"] .var-del`).forEach(btn => {
      btn.onclick = () => api(apiPath, {
        method: 'PUT',
        body: JSON.stringify({ action: 'remove', name: btn.dataset.name }),
      }).then(refreshVariables);
    });
  }

  function esc(s) {
    if (s == null) return '';
    return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;');
  }

  // ── BepInEx Log ──────────────────────────────────────────────────────
  let logOffset = 0;
  let logPollId = null;
  let logAutoScroll = true;
  let logRawText = '';
  let logMetaExtra = '';

  function stopLogPoll() {
    if (logPollId != null) {
      clearInterval(logPollId);
      logPollId = null;
    }
  }

  function startLogPoll() {
    stopLogPoll();
    refreshLog(true);
    logPollId = setInterval(() => refreshLog(false), 1000);
  }

  function logUrl(offset) {
    const p = new URLSearchParams();
    if (offset > 0) p.set('offset', String(offset));
    if (token) p.set('token', token);
    const q = p.toString();
    return '/api/log' + (q ? '?' + q : '');
  }

  /** BepInEx lines start with [Level:  …] or [Level   :  …]. */
  function classifyLogLine(line) {
    if (line.startsWith('[… log truncated')) return 'log-line-muted';
    const m = line.match(/^\[([^\]]+)\]/);
    if (!m) return 'log-line-normal';
    const level = m[1].split(':')[0].trim().toLowerCase();
    if (level === 'info') return 'log-line-info';
    if (level === 'warning') return 'log-line-warn';
    if (level === 'error' || level === 'fatal') return 'log-line-error';
    return 'log-line-normal';
  }

  function renderLogView() {
    const view = document.getElementById('log-view');
    const meta = document.getElementById('log-meta');
    if (!view) return;

    const filter = (document.getElementById('log-filter')?.value || '').trim().toLowerCase();
    const lines = logRawText.split('\n');
    const parts = [];
    let shown = 0;

    for (let i = 0; i < lines.length; i++) {
      const line = lines[i];
      if (filter && !line.toLowerCase().includes(filter)) continue;
      shown++;
      const cls = classifyLogLine(line);
      parts.push('<div class="log-line ' + cls + '">' + esc(line) + '</div>');
    }

    view.innerHTML = parts.join('');
    if (meta) {
      const total = lines.length;
      const lineInfo = filter
        ? shown.toLocaleString() + ' / ' + total.toLocaleString() + ' lines'
        : total.toLocaleString() + ' lines';
      meta.textContent = logMetaExtra ? logMetaExtra + ' · ' + lineInfo : lineInfo;
    }

    if (logAutoScroll) view.scrollTop = view.scrollHeight;
  }

  function ensureLogPanel() {
    const panel = document.getElementById('panel-log');
    if (panel.dataset.built) return;
    panel.dataset.built = '1';
    panel.innerHTML = '<div class="log-panel"><div class="log-view" id="log-view"></div></div>';
  }

  async function refreshLog(full) {
    ensureLogPanel();
    const meta = document.getElementById('log-meta');
    const useOffset = !full && logOffset > 0;

    try {
      const res = await fetch(logUrl(useOffset ? logOffset : 0), {
        headers: token ? { 'X-Timeline-Token': token } : {},
      });
      if (res.status === 401) {
        handleUnauthorized();
        return;
      }
      if (!res.ok) throw new Error(await res.text());
      const text = await res.text();
      const newOffset = parseInt(res.headers.get('X-Log-Offset') || '0', 10);
      const start = res.headers.get('X-Log-Start') || '0';
      const path = res.headers.get('X-Log-Path') || 'output_log.txt';
      const truncated = res.headers.get('X-Log-Truncated') === 'true';

      if (!useOffset || start === '0') logRawText = text;
      else if (text.length > 0) logRawText += text;

      logOffset = newOffset;
      logMetaExtra = path + ' — ' + newOffset.toLocaleString() + ' bytes' + (truncated ? ' (tail)' : '');
      renderLogView();
    } catch (e) {
      if (meta) meta.textContent = 'Error: ' + e.message;
    }
  }

  function initLogChrome() {
    const filter = document.getElementById('log-filter');
    if (filter) filter.addEventListener('input', renderLogView);
    const reload = document.getElementById('btn-log-refresh');
    if (reload) reload.addEventListener('click', () => { logOffset = 0; refreshLog(true); });
    const auto = document.getElementById('log-autoscroll');
    if (auto) auto.addEventListener('change', e => { logAutoScroll = e.target.checked; });
    window.addEventListener('resize', updateChromeLayout);
    updateChromeLayout();
  }

  function initTokenGate() {
    const save = document.getElementById('token-save');
    const input = document.getElementById('token-input');
    if (!save || !input) return;
    save.addEventListener('click', () => applyToken(input.value));
    input.addEventListener('keydown', e => {
      if (e.key === 'Enter') applyToken(input.value);
    });
  }

  function initServiceWorker() {
    if (!('serviceWorker' in navigator)) return;
    navigator.serviceWorker.register('/sw.js', { scope: '/' }).catch(err => {
      console.warn('service worker registration failed', err);
    });
  }

  let appStarted = false;

  function bootApp() {
    if (!token) {
      showTokenGate();
      return;
    }
    hideTokenGate();
    connectSse();
    ensureCategories();
    refreshDashboard();
    if (!appStarted) {
      appStarted = true;
      api('/api/status').then(s => {
        document.title = 'Timeline Remote — ' + (s.url || '');
      }).catch(() => {});
      setInterval(() => {
        const active = document.querySelector('.tab.active');
        if (active && active.dataset.tab === 'timeline' && state.run.isRunning) refreshTimeline();
      }, 1000);
    }
  }

  // ── Init ─────────────────────────────────────────────────────────────
  initLogChrome();
  initTokenGate();
  initServiceWorker();
  bootApp();
})();
