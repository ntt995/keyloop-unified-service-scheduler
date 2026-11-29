-- Reference data (requirements A-10): synthetic, no personal data (data-model.md section 8).
-- Fixed readable UUIDs: the last hex digits say what a row is (d dealership, b bay, a technician,
-- 5e service type, c customer, e vehicle). SeedIds in tests/Keyloop.Scheduler.TestSupport mirrors them.
SET search_path = scheduler;

INSERT INTO dealership (id, name, time_zone) VALUES
  ('00000000-0000-7000-8000-000000000d01', 'Dealership D1', 'Europe/London'),
  ('00000000-0000-7000-8000-000000000d02', 'Dealership D2', 'Europe/London');

-- Monday to Saturday (ISO 1 to 6), 08:00 to 18:00. Sunday has no row, so it is closed.
INSERT INTO dealership_opening_hours (dealership_id, iso_day_of_week, opens_at, closes_at)
SELECT d.id, day, TIME '08:00', TIME '18:00'
FROM dealership AS d
CROSS JOIN generate_series(1, 6) AS day;

-- One lock row per dealership. Without it a booking cannot take the lock (data-model.md section 10.1).
INSERT INTO dealership_booking_lock (dealership_id)
SELECT id FROM dealership;

INSERT INTO service_bay (id, dealership_id, code) VALUES
  ('00000000-0000-7000-8000-000000000b11', '00000000-0000-7000-8000-000000000d01', 'B1'),
  ('00000000-0000-7000-8000-000000000b12', '00000000-0000-7000-8000-000000000d01', 'B2'),
  ('00000000-0000-7000-8000-000000000b21', '00000000-0000-7000-8000-000000000d02', 'B1');

INSERT INTO technician (id, dealership_id, code) VALUES
  ('00000000-0000-7000-8000-000000000a11', '00000000-0000-7000-8000-000000000d01', 'T1'),
  ('00000000-0000-7000-8000-000000000a12', '00000000-0000-7000-8000-000000000d01', 'T2'),
  ('00000000-0000-7000-8000-000000000a13', '00000000-0000-7000-8000-000000000d01', 'T3'),
  ('00000000-0000-7000-8000-000000000a21', '00000000-0000-7000-8000-000000000d02', 'T1');

INSERT INTO service_type (id, code, name, duration_minutes) VALUES
  ('00000000-0000-7000-8000-0000000005e1', 'OIL_CHANGE', 'Oil Change', 60),
  ('00000000-0000-7000-8000-0000000005e2', 'BRAKE_SERVICE', 'Brake Service', 120);

-- T1 at each dealership does both services. T2 and T3 at D1 do Oil Change only.
INSERT INTO technician_qualification (technician_id, service_type_id) VALUES
  ('00000000-0000-7000-8000-000000000a11', '00000000-0000-7000-8000-0000000005e1'),
  ('00000000-0000-7000-8000-000000000a11', '00000000-0000-7000-8000-0000000005e2'),
  ('00000000-0000-7000-8000-000000000a12', '00000000-0000-7000-8000-0000000005e1'),
  ('00000000-0000-7000-8000-000000000a13', '00000000-0000-7000-8000-0000000005e1'),
  ('00000000-0000-7000-8000-000000000a21', '00000000-0000-7000-8000-0000000005e1'),
  ('00000000-0000-7000-8000-000000000a21', '00000000-0000-7000-8000-0000000005e2');

INSERT INTO customer (id) VALUES
  ('00000000-0000-7000-8000-000000000c01'),
  ('00000000-0000-7000-8000-000000000c02');

INSERT INTO vehicle (id, customer_id) VALUES
  ('00000000-0000-7000-8000-000000000e01', '00000000-0000-7000-8000-000000000c01'),
  ('00000000-0000-7000-8000-000000000e02', '00000000-0000-7000-8000-000000000c02');
