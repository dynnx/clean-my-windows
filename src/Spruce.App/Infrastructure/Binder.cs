using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Dispatching;

namespace Spruce.App.Infrastructure;

/// <summary>
/// One-way view updates without XAML bindings: runs an action now and again whenever a named property (or a
/// collection) changes. Changes raised off the UI thread are marshalled back to it. Dispose to unhook (recycled rows).
/// </summary>
public sealed class Binder : IDisposable
{
    private readonly List<Action> _unhook = [];
    private readonly DispatcherQueue? _queue = DispatcherQueue.GetForCurrentThread();
    private bool _disposed;

    /// <summary>Runs <paramref name="apply"/> now and after every change of any of <paramref name="properties"/>.</summary>
    public Binder On(INotifyPropertyChanged? source, string property, Action apply) => On(source, [property], apply);

    public Binder On(INotifyPropertyChanged? source, string[] properties, Action apply)
    {
        apply();
        if (source is null) return this;
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || Array.IndexOf(properties, e.PropertyName) >= 0) Run(apply);
        };
        source.PropertyChanged += handler;
        _unhook.Add(() => source.PropertyChanged -= handler);
        return this;
    }

    /// <summary>Runs <paramref name="apply"/> now and after every collection change.</summary>
    public Binder OnCollection(INotifyCollectionChanged? source, Action apply)
    {
        apply();
        if (source is null) return this;
        NotifyCollectionChangedEventHandler handler = (_, _) => Run(apply);
        source.CollectionChanged += handler;
        _unhook.Add(() => source.CollectionChanged -= handler);
        return this;
    }

    /// <summary>Hooks any event pair (e.g. a view-model event); unhooked on Dispose.</summary>
    public Binder Hook(Action subscribe, Action unsubscribe)
    {
        subscribe();
        _unhook.Add(unsubscribe);
        return this;
    }

    /// <summary>Adds another binder (or any disposable) whose lifetime ends with this one.</summary>
    public Binder Own(IDisposable child)
    {
        _unhook.Add(child.Dispose);
        return this;
    }

    private void Run(Action apply)
    {
        if (_disposed) return;
        if (_queue is null || _queue.HasThreadAccess) apply();
        else _queue.TryEnqueue(() => { if (!_disposed) apply(); });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var u in _unhook) u();
        _unhook.Clear();
    }
}
