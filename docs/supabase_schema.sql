-- ============================================================================
-- RotaElo — Supabase Single Source of Truth Schema
-- Tables: public.app_state (singleton id = 1) & public.tasks (daily tasks)
-- Realtime + Row Level Security (RLS) + Scriptable iOS Widget REST guide
-- ============================================================================

-- 1. Single-row application state (Pomodoro, FACEIT ELO/Level, ESP-32S Idle GIF)
create table if not exists public.app_state (
    id integer primary key default 1 check (id = 1),
    pomodoro_state text not null default 'idle'
        check (pomodoro_state in ('running', 'paused', 'idle')),
    pomodoro_end_at timestamptz null,
    pomodoro_remaining_sec integer not null default 2700 check (pomodoro_remaining_sec >= 0),
    pomodoro_label text not null default '45/15',
    faceit_elo integer not null default 1000 check (faceit_elo >= 100),
    faceit_level integer not null default 4 check (faceit_level between 1 and 10),
    idle_gif_id text not null default 'gengar',
    mobile_snapshot jsonb not null default '{}'::jsonb,
    mobile_actions jsonb not null default '[]'::jsonb,
    updated_at timestamptz not null default now()
);

-- Safe upgrade for existing databases created before v4.1 full mobile sync
alter table public.app_state
    add column if not exists mobile_snapshot jsonb not null default '{}'::jsonb,
    add column if not exists mobile_actions jsonb not null default '[]'::jsonb;

-- Ensure singleton row exists
insert into public.app_state (id)
values (1)
on conflict (id) do nothing;

-- 2. Day-specific special tasks ONLY (no daily habits / weekly timetable routines)
create table if not exists public.tasks (
    id text primary key,
    title text not null check (length(trim(title)) > 0),
    is_done boolean not null default false,
    task_date date not null,
    updated_at timestamptz not null default now()
);

create index if not exists idx_tasks_task_date_updated
    on public.tasks (task_date, updated_at desc);

-- 3. Automatic updated_at trigger
create or replace function public.rotaelo_touch_updated_at()
returns trigger
language plpgsql
as $$
begin
    new.updated_at = now();
    return new;
end;
$$;

drop trigger if exists trg_app_state_updated_at on public.app_state;
create trigger trg_app_state_updated_at
before update on public.app_state
for each row execute function public.rotaelo_touch_updated_at();

drop trigger if exists trg_tasks_updated_at on public.tasks;
create trigger trg_tasks_updated_at
before update on public.tasks
for each row execute function public.rotaelo_touch_updated_at();

-- 4. Enable Supabase Realtime (Postgres Changes)
alter table public.app_state replica identity full;
alter table public.tasks replica identity full;

do $$
begin
    if not exists (
        select 1 from pg_publication_tables
        where pubname = 'supabase_realtime'
          and schemaname = 'public'
          and tablename = 'app_state'
    ) then
        alter publication supabase_realtime add table public.app_state;
    end if;

    if not exists (
        select 1 from pg_publication_tables
        where pubname = 'supabase_realtime'
          and schemaname = 'public'
          and tablename = 'tasks'
    ) then
        alter publication supabase_realtime add table public.tasks;
    end if;
end $$;

-- ============================================================================
-- 5. Row Level Security (RLS) & Tek Kullanıcı Güvenlik Notları
-- ============================================================================
alter table public.app_state enable row level security;
alter table public.tasks enable row level security;

-- ----------------------------------------------------------------------------
-- SEÇENEK A (ÖNERİLEN — Üretim / Auth ile Tek Kullanıcı Kilidi):
-- 1) Supabase Dashboard -> Authentication -> Users kısmından tek bir hesap aç
--    ve "Disable Signups" ayarını aktif et.
-- 2) Kendi User UUID'ni kopyala, aşağıdaki <YOUR_USER_UUID> yerine yaz ve
--    aşağıdaki 2 politikayı çalıştır (SEÇENEK B'yi sil/çalıştırma).
-- ----------------------------------------------------------------------------
/*
drop policy if exists "rotaelo_owner_app_state" on public.app_state;
create policy "rotaelo_owner_app_state"
on public.app_state
for all
to authenticated
using (auth.uid() = '<YOUR_USER_UUID>'::uuid)
with check (auth.uid() = '<YOUR_USER_UUID>'::uuid);

drop policy if exists "rotaelo_owner_tasks" on public.tasks;
create policy "rotaelo_owner_tasks"
on public.tasks
for all
to authenticated
using (auth.uid() = '<YOUR_USER_UUID>'::uuid)
with check (auth.uid() = '<YOUR_USER_UUID>'::uuid);
*/

-- ----------------------------------------------------------------------------
-- SEÇENEK B (Hızlı Kişisel Kullanım & iPhone Scriptable Widget Uyumu):
-- Yalnızca kişisel cihazlarında kullanacaksan ve giriş ekranı olmadan anon key
-- ile hızlıca bağlanmak istiyorsan bu politikaları kullanabilirsin.
-- NOT: Anon key internette açık bir repo/URL içinde paylaşılırsa herkes erişebilir;
-- PWA'yı kendi gizli Vercel adresinde tut veya yukarıdaki Seçenek A'ya geç.
-- ----------------------------------------------------------------------------
drop policy if exists "rotaelo_personal_app_state" on public.app_state;
create policy "rotaelo_personal_app_state"
on public.app_state
for all
to anon, authenticated
using (id = 1)
with check (id = 1);

drop policy if exists "rotaelo_personal_tasks" on public.tasks;
create policy "rotaelo_personal_tasks"
on public.tasks
for all
to anon, authenticated
using (true)
with check (true);

-- ============================================================================
-- 6. iPhone Scriptable Widget — Hazır REST API Örnek Sorguları
-- Headerlar:
--   apikey: <SUPABASE_ANON_KEY>
--   Authorization: Bearer <SUPABASE_ANON_KEY veya USER_JWT>
--
-- A) Durum + FACEIT + Pomodoro:
--    GET https://<PROJECT_REF>.supabase.co/rest/v1/app_state?id=eq.1&select=pomodoro_state,pomodoro_end_at,pomodoro_remaining_sec,pomodoro_label,faceit_elo,faceit_level,idle_gif_id
--
-- B) Bugünün Özel Görevleri (YYYY-MM-DD):
--    GET https://<PROJECT_REF>.supabase.co/rest/v1/tasks?task_date=eq.2026-12-19&select=id,title,is_done&order=is_done.asc,updated_at.asc
-- ============================================================================
