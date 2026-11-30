// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Telemetry;
using Duende.Storage.PostgreSql;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Storage.IntegrationTests;

public partial class Stores(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StoreBatchOperations(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StoreLinkOperations(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StoreLinkQueryTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StoreLinkIntegrityTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StoreOutboxOperations(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class OutboxProcessorTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StoreTtlTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StoreTryReadManyTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class PurgeExpiredTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class PurgePoolTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class FilterTranslatorIntegrationTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreArrayFilterTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreBasicExpressionTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreCountTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreCursorPagingTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreDsoVersionTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreCursorTraversalTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreGuidFieldTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreCaseSensitivityTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StoreKeyCaseSensitivityTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStorePagingTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreSortTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class QueryStoreLinkFilterTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class SystemTimestampQueryTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class StorageWireupTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);
}

public partial class InstrumentedStorageEngineWiringTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);

    private static string ExpectedDbSystem => StorageTelemetryConstants.DatabaseProviders.PostgreSql;
}

[Collection("PostgreSqlIntegration")]
public partial class StorageDescriptionWiringTests(AspireFixture fixture)
{
    private IStorageFixtureFactory FixtureFactory { get; } = new PostgreSqlStorageEngineFixtureFactory(fixture);

    private static string ExpectedEngine => "PostgreSql";

    private static IEnumerable<string> GetConnectionStrings(IStorageFixture storageFixture) =>
        storageFixture.ServiceProvider.GetServices<ProvisionedTestDatabase>().Select(x => x.ConnectionString);
}
