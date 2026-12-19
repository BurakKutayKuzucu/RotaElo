import { createClient } from 'https://esm.sh/@supabase/supabase-js@2';

const STORAGE_KEY = 'rotaelo_supabase_cfg_v1';

const GIF_OPTIONS = [
  { id: 'gengar', name: 'Gengar' },
  { id: 'retro_cat', name: 'Retro Kedi' },
  { id: 'cyber_cat', name: 'Piksel Kedi' },
  { id: 'waveform', name: 'EE Dalga' },
  { id: 'coffee', name: 'Kahve Buharı' },
  { id: 'radar', name: 'Minimal Radar' }
];

const FACEIT_LEVELS = [
  { level: 1, min: 100, max: 500, color: '#9CA3AF' },
  { level: 2, min: 501, max: 750, color: '#22C55E' },
  { level: 3, min: 751, max: 900, color: '#22C55E' },
  { level: 4, min: 901, max: 1050, color: '#EAB308' },
  { level: 5, min: 1051, max: 1200, color: '#EAB308' },
  { level: 6, min: 1201, max: 1350, color: '#EAB308' },
  { level: 7, min: 1351, max: 1530, color: '#EAB308' },
  { level: 8, min: 1531, max: 1750, color: '#F97316' },
  { level: 9, min: 1751, max: 2000, color: '#F97316' },
  { level: 10, min: 2001, max: null, color: '#FF5500' }
];

const dom = {
  syncDot: document.getElementById('syncDot'),
  syncStatusText: document.getElementById('syncStatusText'),
  setupBanner: document.getElementById('setupBanner'),
  faceitRing: document.getElementById('faceitRing'),
  faceitLevelText: document.getElementById('faceitLevelText'),
  faceitEloText: document.getElementById('faceitEloText'),
  faceitTierTag: document.getElementById('faceitTierTag'),
  faceitNextText: document.getElementById('faceitNextText'),
  faceitBarFill: document.getElementById('faceitBarFill'),
  pomoStatePill: document.getElementById('pomoStatePill'),
  pomoClock: document.getElementById('pomoClock'),
  pomoLabelInput: document.getElementById('pomoLabelInput'),
  pomoToggleBtn: document.getElementById('pomoToggleBtn'),
  pomoResetBtn: document.getElementById('pomoResetBtn'),
  todayDatePill: document.getElementById('todayDatePill'),
  taskForm: document.getElementById('taskForm'),
  newTaskInput: document.getElementById('newTaskInput'),
  taskList: document.getElementById('taskList'),
  taskEmptyHint: document.getElementById('taskEmptyHint'),
  activeGifPill: document.getElementById('activeGifPill'),
  gifGrid: document.getElementById('gifGrid'),
  settingsModal: document.getElementById('settingsModal'),
  cfgUrl: document.getElementById('cfgUrl'),
  cfgKey: document.getElementById('cfgKey'),
  cfgEmail: document.getElementById('cfgEmail'),
  cfgPassword: document.getElementById('cfgPassword'),
  settingsMsg: document.getElementById('settingsMsg')
};

let supabase = null;
let realtimeChannel = null;
let defaultDurationSec = 45 * 60;
let labelSaveTimer = null;

let appState = {
  id: 1,
  pomodoro_state: 'idle',
  pomodoro_end_at: null,
  pomodoro_remaining_sec: 45 * 60,
  pomodoro_label: '45/15',
  faceit_elo: 1000,
  faceit_level: 4,
  idle_gif_id: 'gengar'
};

let todayTasks = [];

function getTodayDateKey() {
  const d = new Date();
  const y = d.getFullYear();
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${y}-${m}-${day}`;
}

function getFaceitInfo(eloRaw) {
  const elo = Math.max(100, Number(eloRaw) || 1000);
  const tier = FACEIT_LEVELS.find(t => t.max === null || elo <= t.max) || FACEIT_LEVELS[FACEIT_LEVELS.length - 1];
  if (tier.max === null) {
    return { elo, level: 10, color: tier.color, progress: 1, nextText: 'MAX LEVEL · Level 10' };
  }
  const span = Math.max(1, tier.max - tier.min + 1);
  const progress = Math.min(1, Math.max(0, (elo - tier.min) / span));
  const remain = Math.max(1, tier.max + 1 - elo);
  return { elo, level: tier.level, color: tier.color, progress, nextText: `${remain} ELO → Lv. ${tier.level + 1}` };
}

function computeRemainingSec() {
  if (appState.pomodoro_state === 'running' && appState.pomodoro_end_at) {
    const endMs = Date.parse(appState.pomodoro_end_at);
    if (!Number.isNaN(endMs)) {
      return Math.max(0, Math.round((endMs - Date.now()) / 1000));
    }
  }
  if (appState.pomodoro_state === 'paused') {
    return Math.max(0, Number(appState.pomodoro_remaining_sec) || defaultDurationSec);
  }
  return Math.max(60, Number(appState.pomodoro_remaining_sec) || defaultDurationSec);
}

function formatClock(totalSec) {
  const s = Math.max(0, Math.floor(totalSec));
  const mm = String(Math.floor(s / 60)).padStart(2, '0');
  const ss = String(s % 60).padStart(2, '0');
  return `${mm}:${ss}`;
}

function setSyncStatus(mode, text) {
  dom.syncDot.className = `brand-dot ${mode}`;
  dom.syncStatusText.textContent = text;
}

function loadConfig() {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw);
      if (parsed?.url && parsed?.anonKey) return parsed;
    }
  } catch {}

  const env = window.ROTAELO_ENV;
  if (env?.SUPABASE_URL && env?.SUPABASE_ANON_KEY) {
    return { url: env.SUPABASE_URL.trim(), anonKey: env.SUPABASE_ANON_KEY.trim() };
  }
  return null;
}

function renderFaceit() {
  const info = getFaceitInfo(appState.faceit_elo);
  dom.faceitLevelText.textContent = String(info.level);
  dom.faceitLevelText.style.color = info.color;
  dom.faceitRing.style.borderColor = info.color;
  dom.faceitEloText.textContent = `${info.elo.toLocaleString('tr-TR')} ELO`;
  dom.faceitTierTag.textContent = `LVL ${info.level}`;
  dom.faceitNextText.textContent = info.nextText;
  dom.faceitBarFill.style.width = `${Math.round(info.progress * 100)}%`;
  dom.faceitBarFill.style.background = info.color;
}

function renderPomodoro() {
  const rem = computeRemainingSec();
  dom.pomoClock.textContent = formatClock(rem);

  const st = appState.pomodoro_state || 'idle';
  if (st === 'running') {
    dom.pomoStatePill.textContent = 'ODAK';
    dom.pomoStatePill.className = 'pill pill-running';
    dom.pomoToggleBtn.textContent = 'Duraklat';
  } else if (st === 'paused') {
    dom.pomoStatePill.textContent = 'DURAKLATILDI';
    dom.pomoStatePill.className = 'pill pill-paused';
    dom.pomoToggleBtn.textContent = 'Devam Et';
  } else {
    dom.pomoStatePill.textContent = 'HAZIR';
    dom.pomoStatePill.className = 'pill pill-muted';
    dom.pomoToggleBtn.textContent = 'Başlat';
  }

  if (document.activeElement !== dom.pomoLabelInput) {
    dom.pomoLabelInput.value = appState.pomodoro_label || '';
  }
}

function renderTasks() {
  dom.todayDatePill.textContent = getTodayDateKey();
  dom.taskList.innerHTML = '';

  const sorted = [...todayTasks].sort((a, b) => Number(a.is_done) - Number(b.is_done));
  dom.taskEmptyHint.classList.toggle('hidden', sorted.length > 0);

  for (const task of sorted) {
    const li = document.createElement('li');
    li.className = `task-item${task.is_done ? ' done' : ''}`;

    const checkBtn = document.createElement('button');
    checkBtn.type = 'button';
    checkBtn.className = 'task-check';
    checkBtn.textContent = task.is_done ? '✓' : '';
    checkBtn.addEventListener('click', () => toggleTask(task));

    const titleEl = document.createElement('span');
    titleEl.className = 'task-title';
    titleEl.textContent = task.title;
    titleEl.addEventListener('click', () => toggleTask(task));

    const delBtn = document.createElement('button');
    delBtn.type = 'button';
    delBtn.className = 'task-del';
    delBtn.textContent = '✕';
    delBtn.setAttribute('aria-label', 'Sil');
    delBtn.addEventListener('click', () => deleteTask(task));

    li.append(checkBtn, titleEl, delBtn);
    dom.taskList.appendChild(li);
  }
}

function renderGifPicker() {
  const currentId = (appState.idle_gif_id || 'gengar').toLowerCase();
  dom.activeGifPill.textContent = currentId;
  dom.gifGrid.innerHTML = '';

  for (const opt of GIF_OPTIONS) {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = `gif-btn${opt.id === currentId ? ' active' : ''}`;
    btn.innerHTML = `<span>${opt.name}</span><span>${opt.id === currentId ? '●' : ''}</span>`;
    btn.addEventListener('click', () => selectIdleGif(opt.id));
    dom.gifGrid.appendChild(btn);
  }
}

function renderAll() {
  renderFaceit();
  renderPomodoro();
  renderTasks();
  renderGifPicker();
}

async function pushAppStatePatch(patch) {
  appState = { ...appState, ...patch, id: 1, updated_at: new Date().toISOString() };
  renderAll();
  if (!supabase) return;

  const { error } = await supabase.from('app_state').upsert(appState, { onConflict: 'id' });
  if (error) {
    setSyncStatus('offline', `Yazma hatası: ${error.message}`);
  }
}

async function togglePomodoro() {
  const st = appState.pomodoro_state;
  const label = dom.pomoLabelInput.value.trim() || appState.pomodoro_label || '45/15';

  if (st === 'running') {
    const rem = Math.max(1, computeRemainingSec());
    await pushAppStatePatch({
      pomodoro_state: 'paused',
      pomodoro_end_at: null,
      pomodoro_remaining_sec: rem,
      pomodoro_label: label
    });
  } else {
    const rem = st === 'paused' ? Math.max(1, computeRemainingSec()) : defaultDurationSec;
    const endIso = new Date(Date.now() + rem * 1000).toISOString();
    await pushAppStatePatch({
      pomodoro_state: 'running',
      pomodoro_end_at: endIso,
      pomodoro_remaining_sec: rem,
      pomodoro_label: label
    });
  }
}

async function resetPomodoro() {
  const label = dom.pomoLabelInput.value.trim() || appState.pomodoro_label || '45/15';
  await pushAppStatePatch({
    pomodoro_state: 'idle',
    pomodoro_end_at: null,
    pomodoro_remaining_sec: defaultDurationSec,
    pomodoro_label: label
  });
}

async function applyPreset(mins, label) {
  defaultDurationSec = mins * 60;
  dom.pomoLabelInput.value = label;
  await pushAppStatePatch({
    pomodoro_state: 'idle',
    pomodoro_end_at: null,
    pomodoro_remaining_sec: defaultDurationSec,
    pomodoro_label: label
  });
}

async function selectIdleGif(gifId) {
  await pushAppStatePatch({ idle_gif_id: gifId });
}

async function addTask(titleRaw) {
  const title = titleRaw.trim();
  if (!title || !supabase) return;

  const row = {
    id: crypto.randomUUID ? crypto.randomUUID().replace(/-/g, '') : `pwa_${Date.now()}`,
    title,
    is_done: false,
    task_date: getTodayDateKey(),
    updated_at: new Date().toISOString()
  };

  todayTasks.push(row);
  renderTasks();

  const { error } = await supabase.from('tasks').upsert(row, { onConflict: 'id' });
  if (error) {
    setSyncStatus('offline', `Görev eklenemedi: ${error.message}`);
  }
}

async function toggleTask(task) {
  const nextDone = !task.is_done;
  task.is_done = nextDone;
  task.updated_at = new Date().toISOString();
  renderTasks();
  if (!supabase) return;

  const { error } = await supabase
    .from('tasks')
    .update({ is_done: nextDone, updated_at: task.updated_at })
    .eq('id', task.id);

  if (error) {
    setSyncStatus('offline', `Güncellenemedi: ${error.message}`);
  }
}

async function deleteTask(task) {
  todayTasks = todayTasks.filter(t => t.id !== task.id);
  renderTasks();
  if (!supabase) return;

  const { error } = await supabase.from('tasks').delete().eq('id', task.id);
  if (error) {
    setSyncStatus('offline', `Silinemedi: ${error.message}`);
  }
}

async function fetchInitialData() {
  if (!supabase) return;
  const today = getTodayDateKey();

  const [{ data: stateRow, error: stateErr }, { data: taskRows, error: tasksErr }] = await Promise.all([
    supabase.from('app_state').select('*').eq('id', 1).maybeSingle(),
    supabase.from('tasks').select('*').eq('task_date', today).order('updated_at', { ascending: true })
  ]);

  if (stateErr || tasksErr) {
    setSyncStatus('offline', (stateErr || tasksErr).message);
    return;
  }

  if (stateRow) appState = { ...appState, ...stateRow };
  todayTasks = Array.isArray(taskRows) ? taskRows : [];
  renderAll();
}

async function connectSupabase(cfg) {
  if (realtimeChannel && supabase) {
    try { await supabase.removeChannel(realtimeChannel); } catch {}
    realtimeChannel = null;
  }

  if (!cfg?.url || !cfg?.anonKey) {
    supabase = null;
    dom.setupBanner.classList.remove('hidden');
    setSyncStatus('offline', 'Supabase ayarı gerekli');
    return;
  }

  dom.setupBanner.classList.add('hidden');
  setSyncStatus('', 'Supabase bağlanıyor...');

  supabase = createClient(cfg.url, cfg.anonKey, {
    auth: { persistSession: true, autoRefreshToken: true }
  });

  await fetchInitialData();

  realtimeChannel = supabase
    .channel('rotaelo-pwa-realtime')
    .on(
      'postgres_changes',
      { event: '*', schema: 'public', table: 'app_state', filter: 'id=eq.1' },
      payload => {
        if (payload.new) {
          appState = { ...appState, ...payload.new };
          renderAll();
        }
      }
    )
    .on(
      'postgres_changes',
      { event: '*', schema: 'public', table: 'tasks' },
      payload => {
        const today = getTodayDateKey();
        if (payload.eventType === 'DELETE' && payload.old?.id) {
          todayTasks = todayTasks.filter(t => t.id !== payload.old.id);
          renderTasks();
          return;
        }
        const rec = payload.new;
        if (!rec?.id) return;
        if (rec.task_date !== today) {
          todayTasks = todayTasks.filter(t => t.id !== rec.id);
          renderTasks();
          return;
        }
        const idx = todayTasks.findIndex(t => t.id === rec.id);
        if (idx >= 0) todayTasks[idx] = rec;
        else todayTasks.push(rec);
        renderTasks();
      }
    )
    .subscribe(status => {
      if (status === 'SUBSCRIBED') {
        setSyncStatus('online', 'Canlı senkron aktif');
      } else if (status === 'CHANNEL_ERROR' || status === 'TIMED_OUT') {
        setSyncStatus('offline', 'Yeniden bağlanıyor...');
      }
    });
}

// Event bindings
dom.pomoToggleBtn.addEventListener('click', togglePomodoro);
dom.pomoResetBtn.addEventListener('click', resetPomodoro);

dom.pomoLabelInput.addEventListener('input', () => {
  clearTimeout(labelSaveTimer);
  labelSaveTimer = setTimeout(() => {
    const val = dom.pomoLabelInput.value.trim();
    if (val && val !== appState.pomodoro_label) {
      pushAppStatePatch({ pomodoro_label: val });
    }
  }, 600);
});

document.querySelectorAll('.chip-btn').forEach(btn => {
  btn.addEventListener('click', () => {
    const mins = Number(btn.dataset.mins) || 45;
    const label = btn.dataset.label || `${mins}/15`;
    applyPreset(mins, label);
  });
});

dom.taskForm.addEventListener('submit', e => {
  e.preventDefault();
  const val = dom.newTaskInput.value;
  dom.newTaskInput.value = '';
  addTask(val);
});

document.getElementById('refreshBtn').addEventListener('click', () => fetchInitialData());

function openSettings() {
  const cfg = loadConfig();
  dom.cfgUrl.value = cfg?.url || '';
  dom.cfgKey.value = cfg?.anonKey || '';
  dom.settingsMsg.textContent = '';
  dom.settingsModal.classList.remove('hidden');
}

function closeSettings() {
  dom.settingsModal.classList.add('hidden');
}

document.getElementById('openSettingsBtn').addEventListener('click', openSettings);
document.getElementById('bannerConfigBtn').addEventListener('click', openSettings);
document.getElementById('closeSettingsBtn').addEventListener('click', closeSettings);
dom.settingsModal.addEventListener('click', e => {
  if (e.target === dom.settingsModal) closeSettings();
});

document.getElementById('saveSettingsBtn').addEventListener('click', async () => {
  const url = dom.cfgUrl.value.trim().replace(/\/+$/, '');
  const anonKey = dom.cfgKey.value.trim();
  const email = dom.cfgEmail.value.trim();
  const password = dom.cfgPassword.value;

  if (!url || !anonKey) {
    dom.settingsMsg.textContent = 'URL ve Anon Key boş bırakılamaz.';
    return;
  }

  localStorage.setItem(STORAGE_KEY, JSON.stringify({ url, anonKey }));
  dom.settingsMsg.textContent = 'Bağlanıyor...';

  await connectSupabase({ url, anonKey });

  if (email && password && supabase) {
    const { error } = await supabase.auth.signInWithPassword({ email, password });
    if (error) {
      dom.settingsMsg.textContent = `Giriş hatası: ${error.message}`;
      return;
    }
    await fetchInitialData();
  }

  closeSettings();
});

document.getElementById('clearSettingsBtn').addEventListener('click', async () => {
  localStorage.removeItem(STORAGE_KEY);
  await connectSupabase(null);
  closeSettings();
});

// Live 1-second countdown redraw + automatic Safari wake resync
setInterval(() => {
  if (appState.pomodoro_state === 'running') {
    const rem = computeRemainingSec();
    dom.pomoClock.textContent = formatClock(rem);
    if (rem === 0) {
      pushAppStatePatch({
        pomodoro_state: 'idle',
        pomodoro_end_at: null,
        pomodoro_remaining_sec: defaultDurationSec
      });
    }
  }
}, 1000);

document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible' && supabase) {
    fetchInitialData();
  }
});

// Register Service Worker for offline shell & iOS standalone PWA
if ('serviceWorker' in navigator) {
  navigator.serviceWorker.register('./sw.js').catch(() => {});
}

// Boot
renderAll();
connectSupabase(loadConfig());
