using System.Threading.Channels;
using PristonTale.Persistence.Abstractions.Security;

namespace PristonTale.Application.Sessions;

// Verifies login passwords on threads of its own. PBKDF2 (PasswordHasher) takes tens of milliseconds of CPU: on the
// thread pool a wave of logins (a reconnection after a restart) would hold the threads the sessions' packets and
// presence run on. Its threads (a quarter of the logical processors, at least one) take the queue in order; past
// Capacity waiting the queue is full and the login answers Busy instead of waiting behind it.
public sealed class PasswordVerifier : IDisposable
{
    public const int Capacity = 256;

    private readonly Channel<Request> _queue;
    private readonly Thread[] _workers;

    public PasswordVerifier() : this(Math.Max(1, Environment.ProcessorCount / 4))
    {
    }

    public PasswordVerifier(int workers, int capacity = Capacity)
    {
        _queue = Channel.CreateBounded<Request>(new BoundedChannelOptions(Math.Max(1, capacity))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        });
        _workers = new Thread[Math.Max(1, workers)];
        for (var index = 0; index < _workers.Length; index++)
        {
            _workers[index] = new Thread(Work) { IsBackground = true, Name = $"Password verifier {index + 1}" };
            _workers[index].Start();
        }
    }

    // Verifications waiting for a thread.
    public int Waiting => _queue.Reader.Count;

    // The verification of password against its stored encoding, or null when the queue is full.
    public Task<bool>? TryVerify(string password, string encoded)
    {
        var request = new Request(password, encoded, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        return _queue.Writer.TryWrite(request) ? request.Done.Task : null;
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        foreach (var worker in _workers)
        {
            worker.Join();
        }
    }

    private void Work()
    {
        var reader = _queue.Reader;
        while (reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
        {
            while (reader.TryRead(out var request))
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
    }

    private sealed record Request(string Password, string Encoded, TaskCompletionSource<bool> Done);
}
