import { createClient } from 'https://esm.sh/@supabase/supabase-js@2';

const STORAGE_KEY = 'rotaelo_supabase_cfg_v1';

const TR_MONTHS = [
  'Ocak', 'Şubat', 'Mart', 'Nisan', 'Mayıs', 'Haziran',
  'Temmuz', 'Ağustos', 'Eylül', 'Ekim', 'Kasım', 'Aralık'
];
const TR_DAYS_SHORT = ['Pzt', 'Sal', 'Çar', 'Per', 'Cum'];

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

const $ = id => document.getElementById(id);

let supabase = null;
let realtimeChannel = null;
let realtimeSubscribed = false;
let reconnectTimer = null;
let connectInFlight = false;
let lastKnownCfg = null;
let activeTab = 'calendar';
let defaultDurationSec = 45 * 60;
let labelSaveTimer = null;
let selectedKind = 'task';

const todayDate = new Date();
let calYear = todayDate.getFullYear();
let calMonth = todayDate.getMonth();
let selectedDateKey = toDateKey(todayDate);
let addDateKey = toDateKey(todayDate);
let ttWeekMonday = getMonday(todayDate);
let ttSelectedDayIdx = Math.min(4, Math.max(0, (todayDate.getDay() + 6) % 7));

let appState = {
  id: 1,
  pomodoro_state: 'idle',
  pomodoro_end_at: null,
  pomodoro_remaining_sec: 45 * 60,
  pomodoro_label: '45/15',
  faceit_elo: 1000,
  faceit_level: 4,
  idle_gif_id: 'gengar',
  mobile_snapshot: null,
  mobile_actions: []
};

let legacyTodayTasks = [];

// ==================== DATE & FORMAT HELPERS ====================

function toDateKey(d) {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function parseDateKey(key) {
  const [y, m, d] = (key || toDateKey(new Date())).split('-').map(Number);
  return new Date(y, (m || 1) - 1, d || 1);
}

function addDays(d, delta) {
  const copy = new Date(d.getFullYear(), d.getMonth(), d.getDate());
  copy.setDate(copy.getDate() + delta);
  return copy;
}

function getMonday(d) {
  const copy = new Date(d.getFullYear(), d.getMonth(), d.getDate());
  const offset = (copy.getDay() + 6) % 7;
  copy.setDate(copy.getDate() - offset);
  return copy;
}

function formatDurationTr(minsRaw) {
  const m = Math.max(0, Math.round(minsRaw || 0));
  if (m < 60) return `${m}dk`;
  const h = Math.floor(m / 60);
  const rem = m % 60;
  return rem === 0 ? `${h}s` : `${h}s ${rem}dk`;
}

function formatClock(totalSec) {
  const s = Math.max(0, Math.floor(totalSec));
  return `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`;
}

function getFaceitInfo(eloRaw) {
  const elo = Math.max(100, Number(eloRaw) || 1000);
  const tier = FACEIT_LEVELS.find(t => t.max === null || elo <= t.max) || FACEIT_LEVELS[FACEIT_LEVELS.length - 1];
  if (tier.max === null) {
    return { elo, level: 10, color: tier.color, progress: 1, nextText: 'MAX LEVEL · Level 10' };
  }
  const span = Math.max(1, tier.max - tier.min + 1);
  const progress = Math.min(1, Math.max(0, (elo - tier.min) / span));
  return { elo, level: tier.level, color: tier.color, progress, nextText: `${Math.max(1, tier.max + 1 - elo)} ELO → Lv. ${tier.level + 1}` };
}

function computeRemainingSec() {
  if (appState.pomodoro_state === 'running' && appState.pomodoro_end_at) {
    const endMs = Date.parse(appState.pomodoro_end_at);
    if (!Number.isNaN(endMs)) return Math.max(0, Math.round((endMs - Date.now()) / 1000));
  }
  return Math.max(appState.pomodoro_state === 'paused' ? 0 : 60, Number(appState.pomodoro_remaining_sec) || defaultDurationSec);
}

function getSnap() {
  const s = appState.mobile_snapshot;
  return s && typeof s === 'object' && Object.keys(s).length > 0 ? s : null;
}

function setSyncStatus(mode, text) {
  $('syncDot').className = `sync-dot ${mode}`;
  $('syncStatusText').textContent = text;
}

function newActionId() {
  return crypto.randomUUID ? crypto.randomUUID().replace(/-/g, '') : `act_${Date.now()}_${Math.random().toString(36).slice(2, 7)}`;
}

// ==================== SUPABASE SYNC & ACTION QUEUE ====================

function loadConfig() {
  let saved = null;
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw);
      if (parsed?.url && parsed?.anonKey) saved = parsed;
    }
  } catch {}
  if (saved) return saved;

  const env = window.ROTAELO_ENV;
  if (env?.SUPABASE_URL && env?.SUPABASE_ANON_KEY) {
    const cfg = { url: env.SUPABASE_URL.trim(), anonKey: env.SUPABASE_ANON_KEY.trim() };
    // Cache build-injected Vercel config into localStorage so weak mobile networks never lose it
    try { localStorage.setItem(STORAGE_KEY, JSON.stringify(cfg)); } catch {}
    return cfg;
  }
  return lastKnownCfg;
}

async function pushAppStatePatch(patch) {
  appState = { ...appState, ...patch, id: 1, updated_at: new Date().toISOString() };
  renderAll();
  if (!supabase) return;

  try {
    const { error } = await supabase.from('app_state').upsert(appState, { onConflict: 'id' });
    if (error) {
      if ((error.message || '').includes('mobile_snapshot') || (error.message || '').includes('mobile_actions')) {
        const { mobile_snapshot, mobile_actions, ...coreOnly } = appState;
        await supabase.from('app_state').upsert(coreOnly, { onConflict: 'id' });
        return;
      }
      setSyncStatus('offline', `Yazma hatası: ${error.message}`);
    }
  } catch {
    setSyncStatus('', 'Yeniden bağlanıyor...');
    scheduleReconnect(2000);
  }
}

async function enqueueMobileAction(action, optimisticFn) {
  if (typeof optimisticFn === 'function') optimisticFn();

  const existingQueue = Array.isArray(appState.mobile_actions) ? appState.mobile_actions.slice(-25) : [];
  const nextQueue = [...existingQueue, { id: newActionId(), ...action }];

  await pushAppStatePatch({
    mobile_actions: nextQueue,
    mobile_snapshot: appState.mobile_snapshot
  });
}

// ==================== RENDER: TOPBAR & TABS ====================

function switchTab(tab) {
  activeTab = tab;
  document.querySelectorAll('.tab-view').forEach(el => el.classList.add('hidden'));
  const target = $(`view-${tab}`);
  if (target) target.classList.remove('hidden');

  document.querySelectorAll('.nav-tab').forEach(btn => {
    btn.classList.toggle('active', btn.dataset.tab === tab);
  });
  renderAll();
}

function renderTopbar() {
  const info = getFaceitInfo(appState.faceit_elo);
  const ring = $('topLevelRing');
  ring.textContent = String(info.level);
  ring.style.borderColor = info.color;
  ring.style.color = info.color;
  $('topEloVal').textContent = `${info.elo.toLocaleString('tr-TR')} ELO`;

  const pill = $('topPomoPill');
  if (appState.pomodoro_state === 'running' && activeTab !== 'pomodoro') {
    pill.classList.remove('hidden');
    $('topPomoText').textContent = formatClock(computeRemainingSec());
  } else {
    pill.classList.add('hidden');
  }
}

// ==================== RENDER: TAB 1 — CALENDAR, TASKS & HABITS ====================

function getAllTasksMerged() {
  const snap = getSnap();
  if (snap && Array.isArray(snap.tasks)) return snap.tasks;
  // Fallback before rich snapshot arrives
  return legacyTodayTasks.map(t => ({
    id: t.id,
    dateKey: t.task_date,
    title: t.title,
    category: 'Genel',
    colorHex: '#3B82F6',
    kind: 'task',
    points: 50,
    targetCount: 1,
    completedCount: t.is_done ? 1 : 0,
    isDone: !!t.is_done
  }));
}

function renderCalendarTab() {
  const todayKey = toDateKey(new Date());
  const allTasks = getAllTasksMerged();

  // Map dateKey -> unique accent dots (up to 3)
  const dotsByDate = new Map();
  for (const t of allTasks) {
    if (!dotsByDate.has(t.dateKey)) dotsByDate.set(t.dateKey, []);
    const arr = dotsByDate.get(t.dateKey);
    const color = t.colorHex || '#3B82F6';
    if (arr.length < 3 && !arr.includes(color)) arr.push(color);
  }

  $('calMonthTitle').textContent = `${TR_MONTHS[calMonth]} ${calYear}`;
  const grid = $('calGrid');
  grid.innerHTML = '';

  const firstOfMonth = new Date(calYear, calMonth, 1);
  const startOffset = (firstOfMonth.getDay() + 6) % 7;
  const gridStart = addDays(firstOfMonth, -startOffset);

  for (let i = 0; i < 42; i++) {
    const d = addDays(gridStart, i);
    const key = toDateKey(d);
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'cal-day';
    if (d.getMonth() !== calMonth) btn.classList.add('other-month');
    if (key === todayKey) btn.classList.add('today');
    if (key === selectedDateKey) btn.classList.add('selected');

    const num = document.createElement('span');
    num.textContent = String(d.getDate());
    btn.appendChild(num);

    const dotsWrap = document.createElement('span');
    dotsWrap.className = 'cal-dots';
    const colors = dotsByDate.get(key) || [];
    for (const c of colors) {
      const dot = document.createElement('span');
      dot.className = 'cal-dot';
      dot.style.background = key === selectedDateKey ? '#ffffff' : c;
      dotsWrap.appendChild(dot);
    }
    btn.appendChild(dotsWrap);

    btn.addEventListener('click', () => {
      selectedDateKey = key;
      calYear = d.getFullYear();
      calMonth = d.getMonth();
      renderCalendarTab();
    });
    grid.appendChild(btn);
  }

  // Selected day heading & tasks
  const selDate = parseDateKey(selectedDateKey);
  $('selectedDateHeading').textContent = selectedDateKey === todayKey
    ? 'Bugünün Görev & Eventleri'
    : `${selDate.getDate()} ${TR_MONTHS[selDate.getMonth()]} Kayıtları`;
  $('selectedDateBadge').textContent = selectedDateKey;

  const dayTasks = allTasks.filter(t => t.dateKey === selectedDateKey);
  const listEl = $('dayTaskList');
  listEl.innerHTML = '';
  $('dayTaskEmpty').classList.toggle('hidden', dayTasks.length > 0);

  for (const t of dayTasks) {
    const isEvent = t.kind === 'event';
    const target = Math.max(1, Number(t.targetCount) || 1);
    const count = Math.max(0, Number(t.completedCount) || (t.isDone ? target : 0));
    const done = !isEvent && (t.isDone || count >= target);

    const li = document.createElement('li');
    li.className = `row-card${done ? ' done' : ''}`;
    li.style.borderLeftColor = t.colorHex || '#3B82F6';

    if (!isEvent && target === 1) {
      const chk = document.createElement('button');
      chk.type = 'button';
      chk.className = 'check-btn';
      chk.textContent = done ? '✓' : '';
      chk.addEventListener('click', () => stepTask(t, done ? -1 : 1));
      li.appendChild(chk);
    }

    const body = document.createElement('div');
    body.className = 'row-body';
    const title = document.createElement('div');
    title.className = 'row-title';
    title.textContent = t.title;
    body.appendChild(title);

    const meta = document.createElement('div');
    meta.className = 'row-meta';
    const parts = [t.category || (isEvent ? 'Event' : 'Görev')];
    if (t.startTime) parts.push(t.endTime ? `${t.startTime}–${t.endTime}` : t.startTime);
    if (t.location) parts.push(t.location);
    if (!isEvent) parts.push(t.kind === 'bonus' ? `+${t.points || 50} Bonus` : `+${t.points || 50} ELO`);
    meta.textContent = parts.join(' · ');
    body.appendChild(meta);
    li.appendChild(body);

    if (!isEvent && target > 1) {
      li.appendChild(createStepper(`${count}/${target}`, () => stepTask(t, -1), () => stepTask(t, 1)));
    }

    const del = document.createElement('button');
    del.type = 'button';
    del.className = 'del-btn';
    del.textContent = '✕';
    del.addEventListener('click', () => deleteTask(t));
    li.appendChild(del);

    listEl.appendChild(li);
  }

  // Habits (today)
  const snap = getSnap();
  const habits = snap?.habits || [];
  const dueHabits = habits.filter(h => h.isDueToday);
  const offHabits = habits.filter(h => !h.isDueToday);

  const doneDue = dueHabits.filter(h => (h.completedCount || 0) >= (h.targetCount || 1)).length;
  $('habitsProgressPill').textContent = `${doneDue}/${dueHabits.length}`;

  const habitList = $('habitList');
  habitList.innerHTML = '';
  $('habitEmpty').classList.toggle('hidden', dueHabits.length > 0 || offHabits.length > 0);

  for (const h of dueHabits) habitList.appendChild(buildHabitRow(h, false));

  const offSection = $('offdaySection');
  const offList = $('offdayHabitList');
  offList.innerHTML = '';
  if (offHabits.length > 0) {
    offSection.classList.remove('hidden');
    $('offdaySummary').textContent = `Off Günü / Bonus Yapılabilir (${offHabits.length})`;
    for (const h of offHabits) offList.appendChild(buildHabitRow(h, true));
  } else {
    offSection.classList.add('hidden');
  }
}

function buildHabitRow(h, isOff) {
  const target = Math.max(1, Number(h.targetCount) || 1);
  const count = Math.max(0, Number(h.completedCount) || 0);
  const done = count >= target;

  const li = document.createElement('li');
  li.className = `row-card${done ? ' done' : ''}`;
  li.style.borderLeftColor = isOff ? '#06B6D4' : (done ? '#30D158' : '#8B5CF6');

  if (target === 1) {
    const chk = document.createElement('button');
    chk.type = 'button';
    chk.className = 'check-btn';
    chk.textContent = done ? (isOff ? '★' : '✓') : '';
    chk.addEventListener('click', () => stepHabit(h, done ? -1 : 1));
    li.appendChild(chk);
  }

  const body = document.createElement('div');
  body.className = 'row-body';
  const title = document.createElement('div');
  title.className = 'row-title';
  title.textContent = h.title;
  body.appendChild(title);

  const meta = document.createElement('div');
  meta.className = 'row-meta';
  const bits = [isOff ? 'OFF · Bonus' : (h.recurrence || 'Her gün'), `+${h.points} ELO`];
  if (h.streak > 0) bits.push(`${h.streak}g seri`);
  meta.textContent = bits.join(' · ');
  body.appendChild(meta);
  li.appendChild(body);

  if (target > 1) {
    li.appendChild(createStepper(`${count}/${target}`, () => stepHabit(h, -1), () => stepHabit(h, 1)));
  }

  return li;
}

function createStepper(text, onMinus, onPlus) {
  const wrap = document.createElement('div');
  wrap.className = 'stepper';
  const minus = document.createElement('button');
  minus.type = 'button';
  minus.className = 'step-btn';
  minus.textContent = '−';
  minus.addEventListener('click', onMinus);

  const val = document.createElement('span');
  val.className = 'step-val';
  val.textContent = text;

  const plus = document.createElement('button');
  plus.type = 'button';
  plus.className = 'step-btn plus';
  plus.textContent = '+';
  plus.addEventListener('click', onPlus);

  wrap.append(minus, val, plus);
  return wrap;
}

async function addTaskFromForm(titleRaw) {
  const title = titleRaw.trim();
  if (!title) return;
  const id = newActionId();
  const todayKey = toDateKey(new Date());

  // Keep legacy tasks table updated for today's items (ESP-32S / Scriptable widget compat)
  if (selectedDateKey === todayKey && supabase) {
    const row = { id, title, is_done: false, task_date: todayKey, updated_at: new Date().toISOString() };
    legacyTodayTasks.push(row);
    supabase.from('tasks').upsert(row, { onConflict: 'id' }).then(() => {});
  }

  await enqueueMobileAction(
    {
      type: 'task_add',
      itemId: id,
      dateKey: selectedDateKey,
      title,
      kind: selectedKind,
      category: selectedKind === 'bonus' ? 'Event' : (selectedKind === 'event' ? 'Anımsatıcı' : 'Genel'),
      points: selectedKind === 'event' ? 0 : 50,
      targetCount: 1
    },
    () => {
      if (!appState.mobile_snapshot || typeof appState.mobile_snapshot !== 'object') {
        appState.mobile_snapshot = { tasks: [], habits: [], timetable: { sessions: [], attendance: [] }, addictions: { items: [], logs: [] } };
      }
      appState.mobile_snapshot.tasks = appState.mobile_snapshot.tasks || [];
      appState.mobile_snapshot.tasks.push({
        id,
        dateKey: selectedDateKey,
        title,
        category: selectedKind === 'bonus' ? 'Event' : 'Genel',
        colorHex: selectedKind === 'bonus' ? '#06B6D4' : (selectedKind === 'event' ? '#EF4444' : '#3B82F6'),
        kind: selectedKind,
        points: selectedKind === 'event' ? 0 : 50,
        targetCount: 1,
        completedCount: 0,
        isDone: false
      });
    }
  );
}

async function stepTask(t, delta) {
  const target = Math.max(1, Number(t.targetCount) || 1);
  const cur = Math.max(0, Number(t.completedCount) || (t.isDone ? target : 0));
  const next = Math.min(target, Math.max(0, cur + delta));
  if (next === cur) return;

  const todayKey = toDateKey(new Date());
  if (t.dateKey === todayKey && supabase) {
    supabase.from('tasks').update({ is_done: next >= target, updated_at: new Date().toISOString() }).eq('id', t.id).then(() => {});
  }

  await enqueueMobileAction(
    { type: 'task_step', itemId: t.id, dateKey: t.dateKey, delta },
    () => {
      t.completedCount = next;
      t.isDone = next >= target;
    }
  );
}

async function deleteTask(t) {
  if (supabase) supabase.from('tasks').delete().eq('id', t.id).then(() => {});
  legacyTodayTasks = legacyTodayTasks.filter(x => x.id !== t.id);

  await enqueueMobileAction(
    { type: 'task_delete', itemId: t.id, dateKey: t.dateKey },
    () => {
      if (appState.mobile_snapshot?.tasks) {
        appState.mobile_snapshot.tasks = appState.mobile_snapshot.tasks.filter(x => x.id !== t.id);
      }
    }
  );
}

async function stepHabit(h, delta) {
  const target = Math.max(1, Number(h.targetCount) || 1);
  const cur = Math.max(0, Number(h.completedCount) || 0);
  const next = Math.min(target, Math.max(0, cur + delta));
  if (next === cur) return;

  await enqueueMobileAction(
    { type: 'habit_step', itemId: h.id, dateKey: toDateKey(new Date()), delta },
    () => {
      h.completedCount = next;
    }
  );
}

// ==================== RENDER: TAB 2 — ADDICTIONS & SELF-CONTROL ====================

function getOrCreateLocalAddLog(itemId, dateKey) {
  const snap = getSnap();
  if (!snap?.addictions) return null;
  snap.addictions.logs = snap.addictions.logs || [];
  let log = snap.addictions.logs.find(l => l.itemId === itemId && l.dateKey === dateKey);
  if (!log) {
    log = { dateKey, itemId, value: 0, status: 'pending' };
    snap.addictions.logs.push(log);
  }
  return log;
}

function renderAddictionsTab() {
  const todayKey = toDateKey(new Date());
  const d = parseDateKey(addDateKey);
  $('addDateLabel').textContent = addDateKey === todayKey
    ? `Bugün · ${d.getDate()} ${TR_MONTHS[d.getMonth()]}`
    : `${d.getDate()} ${TR_MONTHS[d.getMonth()]} ${d.getFullYear()}`;

  const wrap = $('addictionCardsWrap');
  wrap.innerHTML = '';
  const items = getSnap()?.addictions?.items || [];
  const logs = getSnap()?.addictions?.logs || [];
  $('addictionsEmpty').classList.toggle('hidden', items.length > 0);

  for (const item of items) {
    const log = logs.find(l => l.itemId === item.id && l.dateKey === addDateKey) || { value: 0, status: 'pending' };
    const card = document.createElement('section');
    card.className = `add-card${log.status === 'clean' ? ' clean' : (log.status === 'broken' ? ' broken' : '')}`;

    const top = document.createElement('div');
    top.className = 'add-top';

    const left = document.createElement('div');
    const nameEl = document.createElement('div');
    nameEl.className = 'add-name';
    nameEl.textContent = item.name;
    left.appendChild(nameEl);

    const subEl = document.createElement('div');
    subEl.className = 'add-sub';

    let badgeText = 'Kayıtsız';
    let badgeClass = 'pill pill-muted';

    if (item.trackerType === 'clean_streak') {
      const cnt = log.status === 'broken' ? Math.max(1, log.value || 1) : (log.value || 0);
      subEl.textContent = `Seri: ${item.currentStreak}g · Rekor: ${item.bestStreak}g · +${item.cleanEloReward}/-${item.penaltyElo} ELO`;
      if (log.status === 'clean') { badgeText = 'Temiz (0)'; badgeClass = 'pill pill-green'; }
      else if (cnt >= 1) { badgeText = `Bugün: ${cnt} kez`; badgeClass = 'pill pill-red'; }
    } else if (item.trackerType === 'duration') {
      const limit = Math.max(1, item.dailyLimit || 180);
      subEl.textContent = `${formatDurationTr(log.value)} / ${formatDurationTr(limit)} · +${item.cleanEloReward}/-${item.penaltyElo} ELO`;
      if (log.status === 'clean') { badgeText = 'Limit Altı'; badgeClass = 'pill pill-green'; }
      else if (log.status === 'broken' || log.value > limit) { badgeText = 'Limit Aşıldı'; badgeClass = 'pill pill-red'; }
      else { badgeText = formatDurationTr(log.value); }
    } else {
      const cost = (log.value || 0) * (Number(item.unitPriceTl) || 0);
      const packPart = item.unitsPerPack > 1 ? ` · ${((log.value || 0) / item.unitsPerPack).toFixed(2)} pkt` : '';
      const costPart = cost > 0 ? ` · ${Math.round(cost)} TL` : '';
      subEl.textContent = `${log.value || 0} ${item.unitName}${packPart}${costPart} (Limit: ${item.dailyLimit})`;
      if (log.status === 'clean') { badgeText = 'Temiz'; badgeClass = 'pill pill-green'; }
      else if (log.status === 'broken') { badgeText = 'Limit Aşıldı'; badgeClass = 'pill pill-red'; }
      else { badgeText = `${log.value || 0} ${item.unitName}`; }
    }

    left.appendChild(subEl);
    const badge = document.createElement('span');
    badge.className = badgeClass;
    badge.textContent = badgeText;
    top.append(left, badge);
    card.appendChild(top);

    // Progress bar for duration / counter with limit > 0
    if (item.trackerType !== 'clean_streak' && item.dailyLimit > 0) {
      const ratio = Math.min(1, (log.value || 0) / item.dailyLimit);
      const track = document.createElement('div');
      track.className = 'progress-track';
      const fill = document.createElement('div');
      fill.className = 'progress-fill';
      fill.style.width = `${Math.round(ratio * 100)}%`;
      fill.style.background = (log.value || 0) > item.dailyLimit ? '#ff453a' : (ratio >= 0.8 ? '#ff9f0a' : '#30d158');
      track.appendChild(fill);
      card.appendChild(track);
    }

    // Action buttons
    const actions = document.createElement('div');
    actions.className = 'add-actions';

    if (item.trackerType === 'clean_streak') {
      actions.append(
        makeActBtn(`✓ Temiz (+${item.cleanEloReward})`, 'green', () => triggerAddictionClean(item, true)),
        makeActBtn('+1', 'red', () => triggerAddictionAdjust(item, 1)),
        makeActBtn('−1', '', () => triggerAddictionAdjust(item, -1)),
        makeActBtn('Geri Al', '', () => triggerAddictionUndo(item))
      );
    } else if (item.trackerType === 'duration') {
      actions.append(
        makeActBtn(`✓ Limit Altı`, 'green', () => triggerAddictionClean(item, false)),
        makeActBtn('+15dk', '', () => triggerAddictionAdjust(item, 15)),
        makeActBtn('+30dk', '', () => triggerAddictionAdjust(item, 30)),
        makeActBtn('+1s', '', () => triggerAddictionAdjust(item, 60)),
        makeActBtn('−15dk', '', () => triggerAddictionAdjust(item, -15)),
        makeActBtn('Geri Al', '', () => triggerAddictionUndo(item))
      );
    } else if (item.unitsPerPack >= 20) {
      // Smoking presets
      actions.append(
        makeActBtn('Temiz (0)', 'green', () => triggerAddictionClean(item, true)),
        makeActBtn('+1', '', () => triggerAddictionAdjust(item, 1)),
        makeActBtn('+10', '', () => triggerAddictionAdjust(item, 10)),
        makeActBtn('+20', 'red', () => triggerAddictionAdjust(item, 20)),
        makeActBtn('−1', '', () => triggerAddictionAdjust(item, -1)),
        makeActBtn('Geri Al', '', () => triggerAddictionUndo(item))
      );
    } else {
      actions.append(
        makeActBtn('Temiz (0)', 'green', () => triggerAddictionClean(item, true)),
        makeActBtn('+1', '', () => triggerAddictionAdjust(item, 1)),
        makeActBtn('+2', '', () => triggerAddictionAdjust(item, 2)),
        makeActBtn('−1', '', () => triggerAddictionAdjust(item, -1)),
        makeActBtn('Geri Al', '', () => triggerAddictionUndo(item))
      );
    }

    card.appendChild(actions);
    wrap.appendChild(card);
  }
}

function makeActBtn(label, cls, onClick) {
  const b = document.createElement('button');
  b.type = 'button';
  b.className = `act-btn${cls ? ' ' + cls : ''}`;
  b.textContent = label;
  b.addEventListener('click', onClick);
  return b;
}

async function triggerAddictionAdjust(item, delta) {
  await enqueueMobileAction(
    { type: 'addiction_adjust', itemId: item.id, dateKey: addDateKey, delta },
    () => {
      const log = getOrCreateLocalAddLog(item.id, addDateKey);
      if (!log) return;
      log.value = Math.max(0, (log.value || 0) + delta);
      if (item.trackerType === 'clean_streak') {
        log.status = log.value >= 1 ? 'broken' : 'pending';
      } else {
        log.status = log.value > (item.dailyLimit || 0) ? 'broken' : 'pending';
      }
    }
  );
}

async function triggerAddictionClean(item, resetZero) {
  await enqueueMobileAction(
    { type: 'addiction_clean', itemId: item.id, dateKey: addDateKey, status: resetZero ? 'zero' : 'keep' },
    () => {
      const log = getOrCreateLocalAddLog(item.id, addDateKey);
      if (!log) return;
      if (resetZero) log.value = 0;
      if (item.trackerType !== 'clean_streak' && log.value > (item.dailyLimit || 0)) return;
      log.status = 'clean';
    }
  );
}

async function triggerAddictionUndo(item) {
  await enqueueMobileAction(
    { type: 'addiction_undo', itemId: item.id, dateKey: addDateKey },
    () => {
      const log = getOrCreateLocalAddLog(item.id, addDateKey);
      if (!log) return;
      log.value = 0;
      log.status = 'pending';
    }
  );
}

// ==================== RENDER: TAB 3 — WEEKLY TIMETABLE ====================

function isSessionActiveInWeek(session, weekMondayDate) {
  if (!session.isBiWeekly || !session.anchorDate) return true;
  const anchorMon = getMonday(parseDateKey(session.anchorDate));
  const diffDays = Math.round((weekMondayDate - anchorMon) / 86400000);
  const diffWeeks = Math.round(diffDays / 7);
  return Math.abs(diffWeeks) % 2 === 0;
}

function renderTimetableTab() {
  const friday = addDays(ttWeekMonday, 4);
  $('ttWeekRangeLabel').textContent = `${ttWeekMonday.getDate()} – ${friday.getDate()} ${TR_MONTHS[friday.getMonth()]}`;

  const pillsWrap = $('ttDayPills');
  pillsWrap.innerHTML = '';
  for (let i = 0; i < 5; i++) {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = `day-pill${i === ttSelectedDayIdx ? ' active' : ''}`;
    b.textContent = TR_DAYS_SHORT[i];
    b.addEventListener('click', () => {
      ttSelectedDayIdx = i;
      renderTimetableTab();
    });
    pillsWrap.appendChild(b);
  }

  const targetDow = ttSelectedDayIdx + 1; // DayOfWeek Monday=1..Friday=5
  const targetDateKey = toDateKey(addDays(ttWeekMonday, ttSelectedDayIdx));

  const tt = getSnap()?.timetable;
  const sessions = (tt?.sessions || [])
    .filter(s => s.dayOfWeek === targetDow)
    .sort((a, b) => (a.startTime || '').localeCompare(b.startTime || ''));
  const attendance = tt?.attendance || [];

  const list = $('ttCourseList');
  list.innerHTML = '';
  $('ttEmpty').classList.toggle('hidden', sessions.length > 0);

  for (const s of sessions) {
    const active = isSessionActiveInWeek(s, ttWeekMonday);
    const rec = attendance.find(a => a.sessionId === s.id && a.dateKey === targetDateKey);
    const st = rec?.status || 'pending';

    const card = document.createElement('section');
    card.className = `course-card${active ? '' : ' off-week'}`;
    if (active) card.style.background = s.colorHex || '#8B5CF6';

    const top = document.createElement('div');
    top.className = 'course-top';
    const code = document.createElement('span');
    code.className = 'course-code';
    code.textContent = s.courseCode;
    top.appendChild(code);

    const tag = document.createElement('span');
    tag.className = 'pill';
    tag.style.background = 'rgba(15,23,42,0.7)';
    tag.style.color = '#fff';
    tag.textContent = !active ? 'Bu hafta yok' : (s.isBiWeekly ? '2H · Aktif' : `+${s.xpReward} ELO`);
    top.appendChild(tag);
    card.appendChild(top);

    const info = document.createElement('div');
    info.className = 'course-info';
    info.textContent = `${s.room ? s.room + ' · ' : ''}${s.startTime}–${s.endTime}`;
    card.appendChild(info);

    if (active) {
      const actions = document.createElement('div');
      actions.className = 'course-actions';

      const okBtn = document.createElement('button');
      okBtn.type = 'button';
      okBtn.className = `course-btn${st === 'attended' ? ' active-ok' : ''}`;
      okBtn.textContent = st === 'attended' ? '✓ Katıldım' : `✓ +${s.xpReward}`;
      okBtn.addEventListener('click', () => setCourseAttendance(s, targetDateKey, st === 'attended' ? 'pending' : 'attended'));

      const missBtn = document.createElement('button');
      missBtn.type = 'button';
      missBtn.className = `course-btn${st === 'missed' ? ' active-miss' : ''}`;
      missBtn.textContent = st === 'missed' ? '✕ Katılmadım' : `✕ −${s.xpReward}`;
      missBtn.addEventListener('click', () => setCourseAttendance(s, targetDateKey, st === 'missed' ? 'pending' : 'missed'));

      actions.append(okBtn, missBtn);
      card.appendChild(actions);
    }

    list.appendChild(card);
  }
}

async function setCourseAttendance(session, dateKey, nextStatus) {
  await enqueueMobileAction(
    { type: 'attendance_set', itemId: session.id, dateKey, status: nextStatus },
    () => {
      const att = appState.mobile_snapshot?.timetable?.attendance;
      if (!att) return;
      const idx = att.findIndex(a => a.sessionId === session.id && a.dateKey === dateKey);
      if (nextStatus === 'pending') {
        if (idx >= 0) att.splice(idx, 1);
      } else if (idx >= 0) {
        att[idx].status = nextStatus;
      } else {
        att.push({ dateKey, sessionId: session.id, status: nextStatus });
      }
    }
  );
}

// ==================== RENDER: TAB 4 — POMODORO ====================

function renderPomodoroTab() {
  const rem = computeRemainingSec();
  $('pomoClock').textContent = formatClock(rem);

  const st = appState.pomodoro_state || 'idle';
  const pill = $('pomoStatePill');
  const warpLbl = $('pomoWarpLabel');
  const pomoCard = document.querySelector('#view-pomodoro .pomo-card');
  const wasRunning = pomoCard?.classList.contains('is-running');
  if (pomoCard) {
    pomoCard.classList.toggle('is-running', st === 'running');
    if (st === 'running' && !wasRunning) {
      pomoCard.classList.remove('ripple-burst');
      void pomoCard.offsetWidth;
      pomoCard.classList.add('ripple-burst');
    }
  }
  if (st === 'running') {
    pill.textContent = 'ODAK AKTİF';
    pill.className = 'pill';
    if (warpLbl) warpLbl.textContent = 'AKTİF';
  } else if (st === 'paused') {
    pill.textContent = 'DURAKLATILDI';
    pill.className = 'pill pill-paused';
    if (warpLbl) warpLbl.textContent = 'DEVAM';
  } else {
    pill.textContent = 'HAZIR';
    pill.className = 'pill pill-muted';
    if (warpLbl) warpLbl.textContent = 'BAŞLAT';
  }

  const labelInput = $('pomoLabelInput');
  if (document.activeElement !== labelInput) {
    labelInput.value = appState.pomodoro_label || '';
  }

  // Course quick-chips from timetable
  const chipsWrap = $('pomoCourseChips');
  chipsWrap.innerHTML = '';
  const codes = [...new Set((getSnap()?.timetable?.sessions || []).map(s => s.courseCode).filter(Boolean))].slice(0, 6);
  for (const code of codes) {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'course-chip';
    b.textContent = code;
    b.addEventListener('click', () => {
      labelInput.value = code;
      pushAppStatePatch({ pomodoro_label: code });
    });
    chipsWrap.appendChild(b);
  }

  // Weekly goal bar
  const wp = getSnap()?.weeklyPomodoro;
  if (wp) {
    $('pomoGoalPill').textContent = `${wp.completedSessions} / ${wp.goalSessions}`;
    const pct = Math.min(100, Math.round((wp.completedSessions / Math.max(1, wp.goalSessions)) * 100));
    $('pomoGoalBar').style.width = `${pct}%`;
    $('pomoWeekMinsText').textContent = `${formatDurationTr(wp.totalMinutes)} odak`;
    $('pomoWeekEloText').textContent = `+${wp.totalElo} ELO${wp.bonusAwarded ? ' (★ Bonus)' : ''}`;
  }
}

async function togglePomodoro() {
  const st = appState.pomodoro_state;
  const label = $('pomoLabelInput').value.trim() || appState.pomodoro_label || '45/15';
  if (st === 'running') {
    const rem = Math.max(1, computeRemainingSec());
    await pushAppStatePatch({ pomodoro_state: 'paused', pomodoro_end_at: null, pomodoro_remaining_sec: rem, pomodoro_label: label });
  } else {
    const rem = st === 'paused' ? Math.max(1, computeRemainingSec()) : defaultDurationSec;
    await pushAppStatePatch({
      pomodoro_state: 'running',
      pomodoro_end_at: new Date(Date.now() + rem * 1000).toISOString(),
      pomodoro_remaining_sec: rem,
      pomodoro_label: label
    });
  }
}

async function resetPomodoro() {
  const label = $('pomoLabelInput').value.trim() || appState.pomodoro_label || '45/15';
  await pushAppStatePatch({ pomodoro_state: 'idle', pomodoro_end_at: null, pomodoro_remaining_sec: defaultDurationSec, pomodoro_label: label });
}

// ==================== RENDER: TAB 5 — FACEIT PROFILE & ANALYTICS ====================

function renderProfileTab() {
  const snap = getSnap();
  const f = snap?.faceit;
  const info = getFaceitInfo(f?.elo ?? appState.faceit_elo);

  $('faceitLevelText').textContent = String(info.level);
  $('faceitLevelText').style.color = info.color;
  $('faceitRing').style.borderColor = info.color;
  $('faceitEloText').textContent = `${info.elo.toLocaleString('tr-TR')} ELO`;
  $('faceitTierTag').textContent = `LVL ${info.level}`;
  $('faceitNextText').textContent = info.nextText;
  $('faceitBarFill').style.width = `${Math.round(info.progress * 100)}%`;
  $('faceitBarFill').style.background = info.color;
  $('faceitSubMetrics').textContent = `Peak: ${(f?.peakElo ?? info.elo).toLocaleString('tr-TR')} ELO · Seri: ${f?.winStreak ?? 0}W`;

  // 10-day W/L form
  const formWrap = $('faceitFormRow');
  formWrap.innerHTML = '';
  const form = f?.recentForm || Array.from({ length: 10 }, () => ({ result: '-' }));
  for (const entry of form.slice(-10)) {
    const box = document.createElement('div');
    const r = entry.result === 'W' || entry.result === 'L' ? entry.result : '-';
    box.className = `form-box${r !== '-' ? ' ' + r : ''}`;
    box.textContent = r;
    formWrap.appendChild(box);
  }

  // Weekly Pomodoro 7-day bar chart
  const wp = snap?.weeklyPomodoro;
  $('profPomoBadge').textContent = `${wp?.completedSessions ?? 0} seans · ${formatDurationTr(wp?.totalMinutes ?? 0)}`;
  const chart = $('profPomoChart');
  chart.innerHTML = '';
  const days = wp?.days || ['Pzt', 'Sal', 'Çar', 'Per', 'Cum', 'Cmt', 'Paz'].map(d => ({ shortDay: d, minutes: 0 }));
  const maxMin = Math.max(45, ...days.map(d => d.minutes || 0));
  for (const d of days) {
    const col = document.createElement('div');
    col.className = 'bar-col';
    const val = document.createElement('span');
    val.className = 'bar-val';
    val.textContent = d.minutes > 0 ? `${d.minutes}` : '';
    const stick = document.createElement('div');
    stick.className = `bar-stick${d.minutes > 0 ? ' active' : ''}`;
    stick.style.height = `${Math.max(6, Math.round(((d.minutes || 0) / maxMin) * 66))}px`;
    const lbl = document.createElement('span');
    lbl.className = 'bar-lbl';
    lbl.textContent = d.shortDay;
    col.append(val, stick, lbl);
    chart.appendChild(col);
  }

  // Weekly Addictions summary
  const wa = snap?.addictions?.weekly;
  $('profAddSpendBadge').textContent = `${Math.round(wa?.totalCostTl ?? 0)} TL`;
  const grid = $('profAddSummaryGrid');
  grid.innerHTML = '';
  const tiles = [
    { k: 'Sigara', v: `${wa?.smokingUnits ?? 0} dal`, s: `${wa?.smokingPacks ?? 0} pkt · ${Math.round(wa?.smokingCostTl ?? 0)} TL` },
    { k: 'Alkol', v: `${wa?.alcoholUnits ?? 0} adet`, s: `${Math.round(wa?.alcoholCostTl ?? 0)} TL` },
    { k: 'Öz Kontrol', v: `${wa?.selfControlCount ?? 0} kez`, s: `Seri: ${wa?.selfControlStreak ?? 0}g · Rekor: ${wa?.selfControlBestStreak ?? 0}g` },
    { k: 'Ekran Ort.', v: formatDurationTr(wa?.avgScreenMinutes ?? 0), s: 'Günlük ortalama' }
  ];
  for (const tile of tiles) {
    const el = document.createElement('div');
    el.className = 'sum-tile';
    el.innerHTML = `<div class="sum-tile-k">${tile.k}</div><div class="sum-tile-v">${tile.v}</div><div class="sum-tile-s">${tile.s}</div>`;
    grid.appendChild(el);
  }

  // Recent ELO history
  const histEl = $('eloHistoryList');
  histEl.innerHTML = '';
  const hist = f?.recentHistory || [];
  $('eloHistoryEmpty').classList.toggle('hidden', hist.length > 0);
  for (const h of hist) {
    const li = document.createElement('li');
    li.className = 'elo-hist-row';
    const sign = h.delta >= 0 ? `+${h.delta}` : `${h.delta}`;
    li.innerHTML = `<span>${escapeHtml(h.reason || 'ELO')}</span><span class="${h.delta >= 0 ? 'elo-delta-pos' : 'elo-delta-neg'}">${sign} ELO</span>`;
    histEl.appendChild(li);
  }
}

function escapeHtml(s) {
  return String(s).replace(/[&<>"']/g, ch => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[ch]));
}

function renderAll() {
  renderTopbar();
  if (activeTab === 'calendar') renderCalendarTab();
  else if (activeTab === 'addictions') renderAddictionsTab();
  else if (activeTab === 'timetable') renderTimetableTab();
  else if (activeTab === 'pomodoro') renderPomodoroTab();
  else if (activeTab === 'profile') renderProfileTab();
}

// ==================== SUPABASE CONNECTION ====================

function clearReconnectTimer() {
  if (reconnectTimer) {
    clearTimeout(reconnectTimer);
    reconnectTimer = null;
  }
}

function scheduleReconnect(delayMs = 3500) {
  if (reconnectTimer || document.visibilityState !== 'visible') return;
  if (typeof navigator !== 'undefined' && navigator.onLine === false) return;
  reconnectTimer = setTimeout(() => {
    reconnectTimer = null;
    if (document.visibilityState === 'visible' && !realtimeSubscribed) {
      const cfg = loadConfig();
      if (cfg) connectSupabase(cfg);
    }
  }, delayMs);
}

async function fetchInitialData(attempt = 0) {
  if (!supabase) {
    const cfg = loadConfig();
    if (cfg) await connectSupabase(cfg);
    return false;
  }
  const todayKey = toDateKey(new Date());

  try {
    const [{ data: stateRow, error: stateErr }, { data: taskRows, error: tasksErr }] = await Promise.all([
      supabase.from('app_state').select('*').eq('id', 1).maybeSingle(),
      supabase.from('tasks').select('*').eq('task_date', todayKey).order('updated_at', { ascending: true })
    ]);

    if (stateErr || tasksErr) {
      const msg = (stateErr || tasksErr).message || 'Bağlantı hatası';
      if (attempt < 2) {
        setSyncStatus('', 'Yeniden bağlanıyor...');
        setTimeout(() => fetchInitialData(attempt + 1), 1500 * (attempt + 1));
        return false;
      }
      setSyncStatus('offline', msg);
      return false;
    }

    if (stateRow) appState = { ...appState, ...stateRow };
    legacyTodayTasks = Array.isArray(taskRows) ? taskRows : [];
    setSyncStatus('online', realtimeSubscribed ? 'Canlı' : 'Bağlı');
    renderAll();
    return true;
  } catch (err) {
    // iOS Safari throws TypeError: Load failed right as Wi-Fi <-> 5G+ radio wakes up
    if (attempt < 3) {
      setSyncStatus('', 'Yeniden bağlanıyor...');
      setTimeout(() => fetchInitialData(attempt + 1), 1200 * (attempt + 1));
      return false;
    }
    setSyncStatus('offline', navigator.onLine === false ? 'Çevrimdışı' : 'Ağ hatası (↻ dene)');
    return false;
  }
}

async function connectSupabase(cfg) {
  if (connectInFlight) return;
  connectInFlight = true;
  clearReconnectTimer();
  realtimeSubscribed = false;

  try {
    if (realtimeChannel && supabase) {
      try { await supabase.removeChannel(realtimeChannel); } catch {}
      realtimeChannel = null;
    }

    if (!cfg?.url || !cfg?.anonKey) {
      supabase = null;
      $('setupBanner').classList.remove('hidden');
      setSyncStatus('offline', 'Ayar gerekli');
      return;
    }

    lastKnownCfg = cfg;
    $('setupBanner').classList.add('hidden');
    setSyncStatus('', 'Bağlanıyor...');

    supabase = createClient(cfg.url, cfg.anonKey, {
      auth: { persistSession: true, autoRefreshToken: true },
      realtime: { params: { eventsPerSecond: 10 } }
    });

    await fetchInitialData();

    const channelName = `rotaelo-pwa-realtime-${Date.now()}`;
    const myChannel = supabase
      .channel(channelName)
      .on(
        'postgres_changes',
        { event: '*', schema: 'public', table: 'app_state', filter: 'id=eq.1' },
        payload => {
          if (realtimeChannel !== myChannel) return;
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
          if (realtimeChannel !== myChannel) return;
          const todayKey = toDateKey(new Date());
          if (payload.eventType === 'DELETE' && payload.old?.id) {
            legacyTodayTasks = legacyTodayTasks.filter(t => t.id !== payload.old.id);
          } else if (payload.new?.id && payload.new.task_date === todayKey) {
            const idx = legacyTodayTasks.findIndex(t => t.id === payload.new.id);
            if (idx >= 0) legacyTodayTasks[idx] = payload.new;
            else legacyTodayTasks.push(payload.new);
          }
          renderAll();
        }
      );

    realtimeChannel = myChannel;
    myChannel.subscribe(status => {
      if (realtimeChannel !== myChannel) return;
      if (status === 'SUBSCRIBED') {
        realtimeSubscribed = true;
        clearReconnectTimer();
        setSyncStatus('online', 'Canlı');
      } else if (status === 'CHANNEL_ERROR' || status === 'TIMED_OUT' || status === 'CLOSED') {
        realtimeSubscribed = false;
        if (navigator.onLine === false) {
          setSyncStatus('offline', 'Çevrimdışı');
        } else {
          // Keep REST working while scheduling a clean WebSocket reconnect
          setSyncStatus('', 'Yeniden bağlanıyor...');
          scheduleReconnect(3500);
        }
      }
    });
  } finally {
    connectInFlight = false;
  }
}

async function ensureConnectedAndRefresh(forceReconnect = false) {
  if (typeof navigator !== 'undefined' && navigator.onLine === false) {
    setSyncStatus('offline', 'Çevrimdışı');
    return;
  }
  const cfg = loadConfig();
  if (!cfg) {
    setSyncStatus('offline', 'Ayar gerekli');
    return;
  }
  if (!supabase || forceReconnect || !realtimeSubscribed) {
    await connectSupabase(cfg);
  } else {
    await fetchInitialData();
  }
}

// ==================== EVENT WIRING ====================

document.querySelectorAll('.nav-tab').forEach(btn => {
  btn.addEventListener('click', () => switchTab(btn.dataset.tab));
});

$('topEloJumpBtn').addEventListener('click', () => switchTab('profile'));
$('topPomoPill').addEventListener('click', () => switchTab('pomodoro'));
$('refreshBtn').addEventListener('click', () => ensureConnectedAndRefresh(!realtimeSubscribed));

// Calendar nav
$('calPrevBtn').addEventListener('click', () => {
  calMonth--;
  if (calMonth < 0) { calMonth = 11; calYear--; }
  renderCalendarTab();
});
$('calNextBtn').addEventListener('click', () => {
  calMonth++;
  if (calMonth > 11) { calMonth = 0; calYear++; }
  renderCalendarTab();
});
$('calTodayBtn').addEventListener('click', () => {
  const now = new Date();
  calYear = now.getFullYear();
  calMonth = now.getMonth();
  selectedDateKey = toDateKey(now);
  renderCalendarTab();
});

document.querySelectorAll('.kind-chip').forEach(btn => {
  btn.addEventListener('click', () => {
    selectedKind = btn.dataset.kind || 'task';
    document.querySelectorAll('.kind-chip').forEach(b => b.classList.toggle('active', b === btn));
  });
});

$('taskForm').addEventListener('submit', e => {
  e.preventDefault();
  const val = $('newTaskInput').value;
  $('newTaskInput').value = '';
  addTaskFromForm(val);
});

// Addictions nav
$('addPrevDayBtn').addEventListener('click', () => {
  addDateKey = toDateKey(addDays(parseDateKey(addDateKey), -1));
  renderAddictionsTab();
});
$('addNextDayBtn').addEventListener('click', () => {
  addDateKey = toDateKey(addDays(parseDateKey(addDateKey), 1));
  renderAddictionsTab();
});
$('addTodayBtn').addEventListener('click', () => {
  addDateKey = toDateKey(new Date());
  renderAddictionsTab();
});

// Timetable nav
$('ttPrevWeekBtn').addEventListener('click', () => {
  ttWeekMonday = addDays(ttWeekMonday, -7);
  renderTimetableTab();
});
$('ttNextWeekBtn').addEventListener('click', () => {
  ttWeekMonday = addDays(ttWeekMonday, 7);
  renderTimetableTab();
});
$('ttThisWeekBtn').addEventListener('click', () => {
  ttWeekMonday = getMonday(new Date());
  ttSelectedDayIdx = Math.min(4, Math.max(0, (new Date().getDay() + 6) % 7));
  renderTimetableTab();
});

// Pomodoro controls
$('pomoToggleBtn').addEventListener('click', togglePomodoro);
$('pomoResetBtn').addEventListener('click', resetPomodoro);
$('pomoLabelInput').addEventListener('input', () => {
  clearTimeout(labelSaveTimer);
  labelSaveTimer = setTimeout(() => {
    const val = $('pomoLabelInput').value.trim();
    if (val && val !== appState.pomodoro_label) pushAppStatePatch({ pomodoro_label: val });
  }, 600);
});
document.querySelectorAll('.chip-btn').forEach(btn => {
  btn.addEventListener('click', () => {
    const mins = Number(btn.dataset.mins) || 45;
    const label = btn.dataset.label || `${mins}/15`;
    defaultDurationSec = mins * 60;
    $('pomoLabelInput').value = label;
    pushAppStatePatch({ pomodoro_state: 'idle', pomodoro_end_at: null, pomodoro_remaining_sec: defaultDurationSec, pomodoro_label: label });
  });
});

// Settings Modal
function openSettings() {
  const cfg = loadConfig();
  $('cfgUrl').value = cfg?.url || '';
  $('cfgKey').value = cfg?.anonKey || '';
  $('cfgGifSelect').value = (appState.idle_gif_id || 'gengar').toLowerCase();
  $('settingsMsg').textContent = '';
  $('settingsModal').classList.remove('hidden');
}
function closeSettings() { $('settingsModal').classList.add('hidden'); }

$('openSettingsBtn').addEventListener('click', openSettings);
$('bannerConfigBtn').addEventListener('click', openSettings);
$('closeSettingsBtn').addEventListener('click', closeSettings);
$('settingsModal').addEventListener('click', e => { if (e.target === $('settingsModal')) closeSettings(); });

$('saveSettingsBtn').addEventListener('click', async () => {
  const url = $('cfgUrl').value.trim().replace(/\/+$/, '');
  const anonKey = $('cfgKey').value.trim();
  const gifId = $('cfgGifSelect').value || 'gengar';
  const email = $('cfgEmail').value.trim();
  const password = $('cfgPassword').value;

  if (!url || !anonKey) {
    $('settingsMsg').textContent = 'URL ve Key boş bırakılamaz.';
    return;
  }

  localStorage.setItem(STORAGE_KEY, JSON.stringify({ url, anonKey }));
  $('settingsMsg').textContent = 'Kaydediliyor...';
  await connectSupabase({ url, anonKey });

  if (email && password && supabase) {
    const { error } = await supabase.auth.signInWithPassword({ email, password });
    if (error) { $('settingsMsg').textContent = `Giriş hatası: ${error.message}`; return; }
    await fetchInitialData();
  }

  if (gifId !== appState.idle_gif_id) {
    await pushAppStatePatch({ idle_gif_id: gifId });
  }
  closeSettings();
});

$('clearSettingsBtn').addEventListener('click', async () => {
  localStorage.removeItem(STORAGE_KEY);
  try {
    if ('caches' in window) {
      const keys = await caches.keys();
      await Promise.all(keys.map(k => caches.delete(k)));
    }
    if ('serviceWorker' in navigator) {
      const regs = await navigator.serviceWorker.getRegistrations();
      await Promise.all(regs.map(r => r.unregister()));
    }
  } catch {}
  window.location.reload();
});

// Live 1s countdown & iOS wake resync
setInterval(() => {
  if (appState.pomodoro_state === 'running') {
    const rem = computeRemainingSec();
    const formatted = formatClock(rem);
    if (activeTab === 'pomodoro') $('pomoClock').textContent = formatted;
    else $('topPomoText').textContent = formatted;
    if (rem === 0) {
      pushAppStatePatch({ pomodoro_state: 'idle', pomodoro_end_at: null, pomodoro_remaining_sec: defaultDurationSec });
    }
  }
}, 1000);

document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible') {
    // Give iOS cellular/Wi-Fi radio 250ms to resume before refreshing & healing dead WebSockets
    setTimeout(() => ensureConnectedAndRefresh(!realtimeSubscribed), 250);
  }
});

window.addEventListener('pageshow', e => {
  if (e.persisted) ensureConnectedAndRefresh(true);
});

window.addEventListener('online', () => {
  setSyncStatus('', 'Yeniden bağlanıyor...');
  setTimeout(() => ensureConnectedAndRefresh(true), 400);
});

window.addEventListener('offline', () => {
  realtimeSubscribed = false;
  clearReconnectTimer();
  setSyncStatus('offline', 'Çevrimdışı');
});

// Lightweight REST fallback & self-heal every 20s only if Realtime is down while foregrounded
setInterval(() => {
  if (document.visibilityState === 'visible' && navigator.onLine !== false && !realtimeSubscribed && loadConfig()) {
    ensureConnectedAndRefresh(true);
  }
}, 20000);

if ('serviceWorker' in navigator) {
  let reloading = false;
  navigator.serviceWorker.addEventListener('controllerchange', () => {
    if (reloading) return;
    reloading = true;
    window.location.reload();
  });
  navigator.serviceWorker.register('./sw.js', { updateViaCache: 'none' })
    .then(reg => {
      reg.update().catch(() => {});
      document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'visible') reg.update().catch(() => {});
      });
    })
    .catch(() => {});
}

renderAll();
connectSupabase(loadConfig());
