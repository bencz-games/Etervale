using System.Collections.Concurrent;

namespace EtervaleAndroidGame;

// A process-lifetime graphics worker: sessions run serially on one managed thread.
internal sealed class GameSessionWorker : IDisposable
{
    private readonly BlockingCollection<Action> _sessions = new(1);
    private readonly Thread _thread;

    public GameSessionWorker()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Etervale game" };
        _thread.Start();
    }

    public Task RunAsync(Action session)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_sessions.TryAdd(() =>
        {
            try
            {
                session();
                completion.SetResult(true);
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        }))
        {
            throw new InvalidOperationException("A game session is already queued.");
        }

        return completion.Task;
    }

    private void Run()
    {
        foreach (var session in _sessions.GetConsumingEnumerable())
        {
            session();
        }
    }

    public void Dispose()
    {
        _sessions.CompleteAdding();
        _thread.Join();
        _sessions.Dispose();
    }
}
