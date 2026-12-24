using System.Collections.Concurrent;
using System.Reflection;
using PristonTale.Persistence.Abstractions;

namespace PristonTale.Persistence.Sqlite;

// A repository whose every call runs on the SQLite threads (SqliteThreads), on the read lane when the interface marks the
// method [DatabaseRead]. Wrap refuses an interface with a method that returns no task or takes a ref or out parameter
// (the call ends after Invoke returns, so neither could reach the caller), so no method runs on the caller's thread
// unnoticed.
public class SqliteRepositoryProxy : DispatchProxy
{
    private static readonly ConcurrentDictionary<MethodInfo, Func<Func<object?>, object>> Runners = new();

    private object _target = null!;

    public static object Wrap(Type service, object target)
    {
        foreach (var method in service.GetMethods().Concat(service.GetInterfaces().SelectMany(static parent => parent.GetMethods())))
        {
            if (method.ReturnType != typeof(Task) && !(method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)))
            {
                throw new InvalidOperationException($"{service.Name}.{method.Name} does not return a task, so it cannot run on the SQLite threads.");
            }

            if (method.GetParameters().Any(static parameter => parameter.ParameterType.IsByRef))
            {
                throw new InvalidOperationException($"{service.Name}.{method.Name} takes a ref or out parameter, which a call on the SQLite threads cannot return.");
            }
        }

        var proxy = Create(service, typeof(SqliteRepositoryProxy));
        ((SqliteRepositoryProxy)proxy)._target = target;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(method);
        var target = _target;
        return Runners.GetOrAdd(method, Runner)(() => method.Invoke(target, BindingFlags.DoNotWrapExceptions, null, args, null));
    }

    private static Func<Func<object?>, object> Runner(MethodInfo method)
    {
        var read = method.IsDefined(typeof(DatabaseReadAttribute), false);
        if (method.ReturnType == typeof(Task))
        {
            return call => SqliteThreads.Run<bool>(read, () => (Task)call()!);
        }

        var typed = typeof(SqliteRepositoryProxy).GetMethod(nameof(RunTyped), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(method.ReturnType.GetGenericArguments()[0]).CreateDelegate<Func<bool, Func<object?>, object>>();
        return call => typed(read, call);
    }

    private static object RunTyped<T>(bool read, Func<object?> call) => SqliteThreads.Run<T>(read, () => (Task)call()!);
}
