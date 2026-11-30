// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Telemetry;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Storage.IntegrationTests;

public partial class Stores
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StoreBatchOperations
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StoreLinkOperations
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StoreLinkQueryTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StoreLinkIntegrityTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StoreOutboxOperations
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class OutboxProcessorTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StoreTtlTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StoreTryReadManyTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class PurgeExpiredTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class PurgePoolTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class FilterTranslatorIntegrationTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreArrayFilterTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreBasicExpressionTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreCaseSensitivityTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StoreKeyCaseSensitivityTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreCountTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreCursorPagingTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreDsoVersionTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreCursorTraversalTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreLinkFilterTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreGuidFieldTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStorePagingTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class QueryStoreSortTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class SystemTimestampQueryTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class StorageWireupTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();
}

public partial class InstrumentedStorageEngineWiringTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();

    private static string ExpectedDbSystem => StorageTelemetryConstants.DatabaseProviders.Sqlite;
}

public partial class StorageDescriptionWiringTests
{
    private IStorageFixtureFactory FixtureFactory { get; } = new SqliteStorageEngineFixtureFactory();

    private static string ExpectedEngine => "Sqlite";

    private static IEnumerable<string> GetConnectionStrings(IStorageFixture fixture) =>
        [fixture.ServiceProvider.GetRequiredKeyedService<Microsoft.Data.Sqlite.SqliteConnection>(StorageInstanceId.Default).ConnectionString];
}
