// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Diagnostics;

namespace Duende.Platform.UserManagement.Scim;

internal sealed class StorageBatchHook : IDisposable
{
    private const string StorageSourceName = "Duende.Storage";
    private const string AspNetCoreSourceName = "Microsoft.AspNetCore";
    private const string BatchActivityName = "Store.ExecuteBatch";

    private const string TestSourceName = "Duende.Platform.UserManagement.Scim.StorageBatchHook";

    private static readonly ActivitySource TestSource = new(TestSourceName);

    private readonly ActivityListener _listener;
    private readonly Activity _testActivity;
    private readonly Activity? _ambientActivity = Activity.Current;
    private readonly Func<int, Task> _beforeEachBatch;
    private int _batches;

    public StorageBatchHook(Func<int, Task> beforeEachBatch)
    {
        _beforeEachBatch = beforeEachBatch;

        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is StorageSourceName or TestSourceName or AspNetCoreSourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = OnActivityStarted
        };
        ActivitySource.AddActivityListener(_listener);
        Activity.Current = null;
        _testActivity = TestSource.StartActivity("storage-batch-hook")!;
    }

    public void Dispose()
    {
        _testActivity.Dispose();
        Activity.Current = _ambientActivity;
        _listener.Dispose();
    }

    private void OnActivityStarted(Activity activity)
    {
        var isBatchOfThisTest = activity.Source.Name == StorageSourceName
            && activity.OperationName == BatchActivityName
            && activity.TraceId == _testActivity?.TraceId;
        if (isBatchOfThisTest)
        {
            _beforeEachBatch(Interlocked.Increment(ref _batches)).GetAwaiter().GetResult();
        }
    }
}
