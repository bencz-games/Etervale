using System.Collections.Concurrent;

namespace PristonTale.Persistence.Sqlite;

// The threads every SQLite repository call runs on, shared by the process. Microsoft.Data.Sqlite's asynchronous methods
// run synchronously, and a statement that finds the database locked sleeps and retries for up to its command timeout
// (30 s) inside them: on the thread pool those waits would hold the threads the sessions' packets, presence and the
// tick's continuations run on. A call runs here in the caller's execution context, and its task completes for the
// caller on the thread pool. The reads ([DatabaseRead]) have threads of their own, so a write waiting for the lock never
// holds them back (WAL lets reads go on beside a write); the writes take one thread, as SQLite takes one writer at a time.
// A repository body runs here up to its first await that does not complete at once; every SQLite call completes at once.
public static class SqliteThreads
{
    public const int ReadThreads = 4;

    private static readonly BlockingCollection<Work> Reads = Start("SQLite read", ReadThreads);
    private static readonly BlockingCollection<Work> Writes = Start("SQLite write", 1);
    private static int _waiting;

    // Calls waiting for a thread (GameTcpServer's report).
    public static int Waiting => Volatile.Read(ref _waiting);

    // Runs call on a read or write thread; the caller continues on the thread pool. The task ends as call's does, with its
    // result when it is a Task<T> (default for a plain Task).
    internal static Task<T> Run<T>(bool read, Func<Task> call)
    {
        var work = new Work<T>(call, ExecutionContext.Capture());
        Interlocked.Increment(ref _waiting);
        (read ? Reads : Writes).Add(work);
        return work.Done.Task;
    }

    private static BlockingCollection<Work> Start(string name, int count)
    {
        var queue = new BlockingCollection<Work>(new ConcurrentQueue<Work>());
        for (var index = 0; index < count; index++)
        {
            new Thread(() =>
            {
                foreach (var work in queue.GetConsumingEnumerable())
                {
                    Interlocked.Decrement(ref _waiting);
                    work.Execute();
                }
            })
            { IsBackground = true, Name = $"{name} {index + 1}" }.Start();
        }

        return queue;
    }

    private abstract class Work
    {
        public abstract void Execute();
    }

    // Never throws: whatever the call does ends in Done, so no thread of the lane dies with it.
    private sealed class Work<T>(Func<Task> call, ExecutionContext? context) : Work
    {
        public TaskCompletionSource<T> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Execute()
        {
            if (context is null)
            {
                Start();
            }
            else
            {
                // Run also restores the thread's own context afterwards, so what the call sets does not reach the next.
                ExecutionContext.Run(context, static state => ((Work<T>)state!).Start(), this);
            }
        }

        private void Start()
        {
            try
            {
                var task = call() ?? throw new InvalidOperationException("A repository method returned no task.");
                if (task.IsCompleted)
                {
                    Complete(task);
                }
                else
                {
                    task.ContinueWith(static (finished, state) => ((Work<T>)state!).Complete(finished), this, CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
            }
            catch (OperationCanceledException cancelled)
            {
                Done.TrySetCanceled(cancelled.CancellationToken);
            }
            catch (Exception exception)
            {
                Done.TrySetException(exception);
            }
        }

        private void Complete(Task finished)
        {
            if (finished.IsFaulted)
            {
                Done.TrySetException(finished.Exception!.InnerExceptions);
            }
            else if (finished.IsCanceled)
            {
                try
                {
                    finished.GetAwaiter().GetResult();
                }
                catch (OperationCanceledException cancelled)
                {
                    Done.TrySetCanceled(cancelled.CancellationToken);
                }
            }
            else
            {
                Done.TrySetResult(finished is Task<T> typed ? typed.Result : default!);
            }
        }
    }
}
