using Xunit.Sdk;
using Xunit.v3;

// The integration tests share one database, one reset and one clock, so nothing runs in parallel
// (ADR 0009 rule 3). Parallelism inside a single test is unaffected.
[assembly: Parallelization(Mode = ParallelMode.None)]
