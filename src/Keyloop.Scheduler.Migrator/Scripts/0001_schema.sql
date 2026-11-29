-- Schema: data-model.md section 3, verbatim below the search_path line.
-- The init script already sets search_path = scheduler on both roles. Setting it here too keeps
-- this script correct when it runs on a connection that doesn't get the role setting.
SET search_path = scheduler;

CREATE EXTENSION IF NOT EXISTS btree_gist WITH SCHEMA scheduler;

CREATE TABLE dealership (
  id         uuid PRIMARY KEY,
  name       text NOT NULL CHECK (length(name) BETWEEN 1 AND 200),
  time_zone  text NOT NULL CHECK (length(time_zone) BETWEEN 1 AND 64)
);

CREATE TABLE dealership_opening_hours (
  dealership_id    uuid     NOT NULL REFERENCES dealership (id),
  iso_day_of_week  smallint NOT NULL CHECK (iso_day_of_week BETWEEN 1 AND 7),
  opens_at         time     NOT NULL,
  closes_at        time     NOT NULL,
  PRIMARY KEY (dealership_id, iso_day_of_week),
  CHECK (opens_at < closes_at)
);

-- One row per dealership. Bookings lock this row, never the dealership row (§10.1).
CREATE TABLE dealership_booking_lock (
  dealership_id uuid PRIMARY KEY REFERENCES dealership (id)
);

CREATE TABLE service_bay (
  id             uuid PRIMARY KEY,
  dealership_id  uuid NOT NULL REFERENCES dealership (id),
  code           text NOT NULL CHECK (length(code) BETWEEN 1 AND 20),
  CONSTRAINT service_bay_dealership_code_uq UNIQUE (dealership_id, code),
  CONSTRAINT service_bay_dealership_id_uq   UNIQUE (dealership_id, id)
);

CREATE TABLE technician (
  id             uuid PRIMARY KEY,
  dealership_id  uuid NOT NULL REFERENCES dealership (id),
  code           text NOT NULL CHECK (length(code) BETWEEN 1 AND 20),
  CONSTRAINT technician_dealership_code_uq UNIQUE (dealership_id, code),
  CONSTRAINT technician_dealership_id_uq   UNIQUE (dealership_id, id)
);

CREATE TABLE service_type (
  id                uuid PRIMARY KEY,
  code              text NOT NULL UNIQUE CHECK (length(code) BETWEEN 1 AND 40),
  name              text NOT NULL CHECK (length(name) BETWEEN 1 AND 200),
  duration_minutes  integer NOT NULL CHECK (duration_minutes BETWEEN 1 AND 1440)
);

CREATE TABLE technician_qualification (
  technician_id    uuid NOT NULL REFERENCES technician (id),
  service_type_id  uuid NOT NULL REFERENCES service_type (id),
  PRIMARY KEY (technician_id, service_type_id)
);

CREATE TABLE customer (
  id uuid PRIMARY KEY
);

CREATE TABLE vehicle (
  id           uuid PRIMARY KEY,
  customer_id  uuid NOT NULL REFERENCES customer (id),
  CONSTRAINT vehicle_customer_id_uq UNIQUE (customer_id, id)
);

CREATE TABLE appointment (
  id                   uuid        PRIMARY KEY,
  customer_id          uuid        NOT NULL,
  vehicle_id           uuid        NOT NULL,
  service_type_id      uuid        NOT NULL REFERENCES service_type (id),
  dealership_id        uuid        NOT NULL REFERENCES dealership (id),
  service_bay_id       uuid        NOT NULL,
  technician_id        uuid        NOT NULL,
  start_at             timestamptz NOT NULL,
  end_at               timestamptz NOT NULL,
  status               text        NOT NULL,
  idempotency_key      text        NOT NULL,
  request_fingerprint  bytea       NOT NULL,
  created_at           timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT appointment_vehicle_of_customer_fk
    FOREIGN KEY (customer_id, vehicle_id) REFERENCES vehicle (customer_id, id),
  CONSTRAINT appointment_bay_of_dealership_fk
    FOREIGN KEY (dealership_id, service_bay_id) REFERENCES service_bay (dealership_id, id),
  CONSTRAINT appointment_technician_of_dealership_fk
    FOREIGN KEY (dealership_id, technician_id) REFERENCES technician (dealership_id, id),
  CONSTRAINT appointment_technician_qualified_fk
    FOREIGN KEY (technician_id, service_type_id)
    REFERENCES technician_qualification (technician_id, service_type_id),
  CONSTRAINT appointment_interval_ck CHECK (start_at < end_at),
  CONSTRAINT appointment_status_ck CHECK (status IN ('Confirmed')),
  CONSTRAINT appointment_idempotency_key_ck CHECK (length(idempotency_key) BETWEEN 1 AND 255),
  CONSTRAINT appointment_fingerprint_ck CHECK (octet_length(request_fingerprint) = 32),
  CONSTRAINT appointment_idempotency_key_uq UNIQUE (idempotency_key),
  CONSTRAINT appointment_bay_no_overlap EXCLUDE USING gist
    (service_bay_id WITH =, (tstzrange(start_at, end_at, '[)')) WITH &&)
    WHERE (status = 'Confirmed'),
  CONSTRAINT appointment_technician_no_overlap EXCLUDE USING gist
    (technician_id WITH =, (tstzrange(start_at, end_at, '[)')) WITH &&)
    WHERE (status = 'Confirmed'),
  CONSTRAINT appointment_vehicle_no_overlap EXCLUDE USING gist
    (vehicle_id WITH =, (tstzrange(start_at, end_at, '[)')) WITH &&)
    WHERE (status = 'Confirmed')
);

-- Serves the under-lock "what is busy at this dealership" query (§5, statement 6).
CREATE INDEX appointment_dealership_period_ix ON appointment
  USING gist (dealership_id, (tstzrange(start_at, end_at, '[)')))
  WHERE (status = 'Confirmed');
