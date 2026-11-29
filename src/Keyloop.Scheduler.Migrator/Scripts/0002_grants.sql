-- Grants for scheduler_app (data-model.md section 7). Each table is listed explicitly and there are
-- no default privileges, so a new table gets no API access until a migration grants it.
-- The migrator runs as scheduler_owner, which owns every object, so it can grant.

GRANT USAGE ON SCHEMA scheduler TO scheduler_app;

-- Reference data: read only.
GRANT SELECT ON
  scheduler.dealership,
  scheduler.dealership_opening_hours,
  scheduler.service_bay,
  scheduler.technician,
  scheduler.service_type,
  scheduler.technician_qualification,
  scheduler.customer,
  scheduler.vehicle
TO scheduler_app;

-- SELECT ... FOR UPDATE needs UPDATE on at least one column. The table holds no business data
-- (data-model.md section 10.1), so the privilege can't change anything that matters.
GRANT SELECT, UPDATE ON scheduler.dealership_booking_lock TO scheduler_app;

-- Bookings are only ever added: no UPDATE, no DELETE.
GRANT SELECT, INSERT ON scheduler.appointment TO scheduler_app;
