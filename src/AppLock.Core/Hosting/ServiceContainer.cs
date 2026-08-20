using System;
using System.Collections.Generic;

namespace AppLock.Core.Hosting;

/// <summary>
/// Deliberately tiny DI container: singleton registration by factory, lazy resolution and
/// reverse-order disposal. Avoids a NuGet dependency in a security-sensitive app where the
/// whole graph is composed in exactly one place (Bootstrapper).
/// </summary>
public sealed class ServiceContainer : IServiceProvider, IDisposable
{
    private readonly Dictionary<Type, Func<IServiceProvider, object>> _factories = new();
    private readonly Dictionary<Type, object> _instances = new();
    private readonly List<object> _creationOrder = new();
    private readonly object _gate = new();
    private bool _disposed;

    public ServiceContainer AddSingleton<TService>(Func<IServiceProvider, TService> factory)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        lock (_gate)
            _factories[typeof(TService)] = provider => factory(provider);
        return this;
    }

    public ServiceContainer AddInstance<TService>(TService instance)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        lock (_gate)
        {
            _instances[typeof(TService)] = instance;
            _creationOrder.Add(instance);
        }
        return this;
    }

    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_gate)
        {
            if (_instances.TryGetValue(serviceType, out var existing))
                return existing;

            if (!_factories.TryGetValue(serviceType, out var factory))
                return null;

            // Resolution happens under the lock: the graph is built once at startup and the
            // factories are non-reentrant by construction, so contention is a non-issue.
            var created = factory(this);
            _instances[serviceType] = created;
            _creationOrder.Add(created);
            return created;
        }
    }

    public T Get<T>() where T : class =>
        GetService(typeof(T)) as T
        ?? throw new InvalidOperationException($"Service '{typeof(T).Name}' is not registered.");

    public T? GetOptional<T>() where T : class => GetService(typeof(T)) as T;

    public void Dispose()
    {
        List<object> toDispose;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            toDispose = new List<object>(_creationOrder);
        }

        // Reverse order: dependents die before their dependencies.
        for (var i = toDispose.Count - 1; i >= 0; i--)
        {
            if (toDispose[i] is IDisposable disposable)
            {
                try
                {
                    disposable.Dispose();
                }
                catch (Exception)
                {
                    // Shutdown must never throw: a failing monitor cannot block process exit.
                }
            }
        }
    }
}
