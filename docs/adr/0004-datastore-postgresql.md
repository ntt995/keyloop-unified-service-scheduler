# 0004. Datastore: PostgreSQL 18

- **Status:** Accepted (2026-11-28)
- **Date:** 2026-11-28
- **Related:** NFR-1, NFR-2, NFR-5, NFR-8; ADR 0001, 0002, 0005; [`capacity.md`](../design/capacity.md) §2.5

## Context

We need one transactional datastore (ADR 0001) that:
- commits durably before we report `Confirmed` (NFR-2);
- lets the booking's check and insert be atomic under concurrency (NFR-1), ideally with the
  no-overlap invariants I-1, I-2 and I-7 **enforced by the datastore itself**, not only by
  application code;
- is reachable over the network by any number of stateless app instances (NFR-5);
- runs locally with one command (NFR-8) and has a mature .NET driver (ADR 0002);
- holds ~48 GB over 3 years at the design target (capacity §2.5). Size doesn't decide the choice.

Facts checked against official documentation on 2026-11-28:
- PostgreSQL **exclusion constraints** guarantee that no two rows overlap on given columns and
  operators, e.g. `EXCLUDE USING gist (room WITH =, during WITH &&)`, using the `btree_gist`
  extension to combine equality on a scalar column with range overlap. A constraint can have a
  `WHERE` predicate, so it covers only some rows. Sources:
  <https://www.postgresql.org/docs/current/ddl-constraints.html>,
  <https://www.postgresql.org/docs/current/rangetypes.html> (§8.17.10),
  <https://www.postgresql.org/docs/current/sql-createtable.html>,
  <https://www.postgresql.org/docs/current/btree-gist.html>.
- `tstzrange` is a range of `timestamp with time zone`; range constructors default to `[)`
  bounds (half-open, matching FR-2). A violation raises SQLSTATE `23P01` (`exclusion_violation`).
  Sources: rangetypes, <https://www.postgresql.org/docs/current/errcodes-appendix.html>.
- Supported majors: 19 (released 2026-11-19, supported to 2031-11-19) and 18 (18.7, supported
  to 2030-11-14), back to 15. Source: <https://www.postgresql.org/support/versioning/>.
- The Npgsql EF Core provider maps ranges to `NpgsqlRange<T>`, with `Overlaps` and `Contains`
  translated to `&&` and `@>`. Source: <https://www.npgsql.org/efcore/mapping/range.html>.
- SQL Server offers transaction-scoped application locks (`sp_getapplock`) for custom
  serialisation. Source:
  <https://learn.microsoft.com/sql/relational-databases/system-stored-procedures/sp-getapplock-transact-sql>.
  I found no SQL Server feature equivalent to an exclusion constraint. That is an absence I
  could not prove from one page, so it is stated as "not found", not as fact.

## Options considered

### Option A — PostgreSQL 18
- Pros: exclusion constraints on `tstzrange` enforce I-1, I-2 and I-7 inside the database, so a
  bug in application code can't persist a double booking; row locks and advisory locks for
  per-dealership serialisation (ADR 0005); open source with no licence cost; official container
  images for local runs; mature .NET driver and EF Core provider (Npgsql).
- Cons: the .NET provider is maintained by the Npgsql project, not Microsoft; exclusion
  constraints and range types tie the schema to PostgreSQL.

### Option B — SQL Server
- Pros: first-party .NET tooling and EF Core provider from Microsoft; app locks
  (`sp_getapplock`) support per-dealership serialisation.
- Cons: no exclusion constraint found, so the no-overlap invariants would rest on application
  locking alone, or on extra machinery (triggers or a time-slot table); licensing cost for
  production depends on the edition (not assessed in detail).

### Option C — SQLite (embedded)
- Pros: zero setup; a file on disk; transactions serialise all writes, which trivially avoids
  races at this volume.
- Cons: embedded in one process, so several app instances can't share it (breaks the NFR-5
  "could scale out" property); no range types or exclusion constraints; weaker fit for a
  production-like design.

### Option D — Document or key-value store
- Pros: flexible schema.
- Cons: the problem is relational (appointments reference six entities) and needs
  multi-row atomic checks; overlap enforcement would be fully custom. Not a real fit.

## Comparison

| Criterion | A: PostgreSQL 18 | B: SQL Server | C: SQLite | D: Document store |
|---|---|---|---|---|
| NFR-1: invariants enforced by the datastore | Yes, exclusion constraints | Not found natively | No | No |
| NFR-1: per-dealership serialisation | Row or advisory lock | App lock | Single writer | Custom |
| NFR-2 durability | Yes | Yes | Yes | Varies |
| NFR-5 shared by several app instances | Yes | Yes | No | Yes |
| NFR-8 local run in a container | Official image | Image available | No server needed | Image |
| .NET support | Npgsql (third-party, mature) | First-party | Microsoft.Data.Sqlite | Varies |
| Licence cost | None | Edition-dependent (not assessed) | None | Varies |
| Lock-in | Medium (ranges, exclusion) | Low–medium | Low | High |

## Decision

We choose **Option A: PostgreSQL**, pinned to **major version 18**. It is the only option where the
datastore itself guarantees the central invariant (NFR-1), which turns a double-booking bug
from a silent data error into a rejected transaction. Version 18 rather than 19, because 19.0 was
released nine days ago; 18 is mature and supported to November 2030. SQL Server loses because
its first-party tooling doesn't outweigh having no native overlap constraint. SQLite breaks the
scale-out property, and a document store doesn't fit relational, multi-row checks.

## Consequences

- Positive: overlap invariants hold even if application logic has a bug; one free, widely used
  engine for local runs, CI and any later hosting.
- Negative / accepted downsides: PostgreSQL-specific schema features (range types, `btree_gist`,
  exclusion constraints). A third-party .NET provider.
- Cost and difficulty of reversing: medium. The schema and the constraint-violation mapping
  would need rewriting for another engine. The scheduling rules wouldn't change.
- Follow-ups:
  - Phase 3: data model (tables, ranges, indexes, constraints); data-access library ADR;
    migration approach.
  - After acceptance: add the planned `database-design` skill (AGENTS.md §10); record the
    PostgreSQL container in `docs/tooling.md`; decide on a read-only local Database MCP only if
    needed (already assessed in `docs/tooling.md`, needs approval).

## Verification

- Integration test: inserting two overlapping confirmed appointments for the same bay, technician
  or vehicle directly through the datastore fails with SQLSTATE `23P01`.
- Integration test: adjacent intervals (10:00 end / 10:00 start) are both accepted (AC-2).
- NFR-2 test: restart the datastore container after a confirmed booking; the record is still
  there.
