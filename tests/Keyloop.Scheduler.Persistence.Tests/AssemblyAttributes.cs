using Keyloop.Scheduler.TestSupport;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

// One postgres:18 container for the whole assembly (ADR 0009 decision 3).
[assembly: AssemblyFixture(typeof(PostgresFixture))]

// The tests share one database, one reset and (from T4) one clock, so nothing runs in parallel
// (ADR 0009 rule 3). Parallelism inside a single test is unaffected.
[assembly: Parallelization(Mode = ParallelMode.None)]
