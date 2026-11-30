// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

// One AspireFixture (and container connection) is shared by the whole test assembly, without
// putting every test class into one xUnit collection, so test classes run in parallel. Each test
// still gets its own pooled database, so parallel classes don't share data.
[assembly: AssemblyFixture(typeof(Duende.Storage.PostgreSql.AspireFixture))]

// Caps how many test classes run at once, so the database container isn't flooded with
// connections and new databases on machines with many cores.
[assembly: CollectionBehavior(MaxParallelThreads = 8)]