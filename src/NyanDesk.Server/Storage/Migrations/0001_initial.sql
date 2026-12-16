-- NyanDesk control-plane schema, version 0001.
-- Timestamps are timestamptz in UTC; identifiers are the same strings the
-- JSON fallback uses so both backends can be swapped without re-registration.

create table if not exists nd_devices (
    device_code       text primary key check (length(device_code) = 9),
    public_key        text not null,
    fingerprint       text not null check (length(fingerprint) = 64),
    collision_counter bigint not null check (collision_counter >= 0),
    device_name       text not null,
    platform          text not null,
    registered_at     timestamptz not null
);

create index if not exists nd_devices_fingerprint_idx on nd_devices (fingerprint);

create table if not exists nd_audit_events (
    id          bigint generated always as identity primary key,
    occurred_at timestamptz not null,
    kind        text not null,
    session_id  text,
    device_code text,
    detail      text
);

create index if not exists nd_audit_events_occurred_at_idx on nd_audit_events (occurred_at desc);
create index if not exists nd_audit_events_session_idx on nd_audit_events (session_id);
