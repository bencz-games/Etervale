using System.Collections.Concurrent;
using PristonTale.Persistence.Abstractions.Security;

namespace PristonTale.Application.Sessions;

// Verifies login passwords on threads of its own. PBKDF2 (PasswordHasher) takes tens of milliseconds of CPU: on the
// thread pool a wave of logins (a reconnection after a restart) would hold the threads the sessions' packets and
// presence run on. Its threads (a quarter of the logical processors, at least one) block on the queue, so waking them
// needs no pool thread either, and take it in order; past Capacity waiting the queue is full and the login answers Busy
// instead of waiting behind it.
public sealed class PasswordVerifier : IDisposable
{
    public const int Capacity = 256;

    private readonly BlockingCollection<Request> _queue;
    private readonly Thread[] _workers;
    private readonly string _unknownAccount = PasswordHasher.Hash(Guid.NewGuid().ToString("N"));

    public PasswordVerifier() : this(Math.Max(1, Environment.ProcessorCount / 4))
    {
    }

    public PasswordVerifier(int workers, int capacity = Capacity)
    {
        _queue = new BlockingCollection<Request>(new ConcurrentQueue<Request>(), Math.Max(1, capacity));
        _workers = new Thread[Math.Max(1, workers)];
        for (var index = 0; index < _workers.Length; index++)
        {
            _workers[index] = new Thread(Work) { IsBackground = true, Name = $"Password verifier {index + 1}" };
            _workers[index].Start();
        }
    }

    // Verifications waiting for a thread (GameTcpServer's report).
    public int Waiting => _queue.Count;

    // The verification of password against its stored encoding, or null when the queue is full.
    public Task<bool>? TryVerify(string password, string encoded)
    {
        var request = new Request(password, encoded, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        try
        {
            return _queue.TryAdd(request) ? request.Done.Task : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            // Disposed: no more verifications.
            return null;
        }
    }

    // A verification an unknown account goes through like any other (against the hash of a random password made at
    // start), so neither the answer, a full queue's Busy included, nor its time tells whether the account exists.
    public Task<bool>? TryVerifyUnknown(string password) => TryVerify(password, _unknownAccount);

    public void Dispose()
    {
        _queue.CompleteAdding();
        foreach (var worker in _workers)
        {
            worker.Join();
        }

        _queue.Dispose();
    }

    private void Work()
    {
        foreach (var request in _queue.GetConsumingEnumerable())
        {
            try
            {
                request.Done.SetResult(PasswordHasher.Verify(request.Password, request.Encoded));
            }
            catch (Exception exception)
            {
                request.Done.SetException(exception);
            }
        }
    }

    private sealed record Request(string Password, string Encoded, TaskCompletionSource<bool> Done);
}
