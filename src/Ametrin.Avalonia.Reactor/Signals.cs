namespace Ametrin.Avalonia.Reactor;

public interface IReadOnlySignal<out T> : IObservable<T>
{
    T Value { get; }
}

// Subscribers get the current value immediately. Writes are allowed from any thread, and observers are called on the writing thread.
public sealed class Signal<T>(T initial) : IReadOnlySignal<T>
{
    private readonly Lock gate = new();
    private IObserver<T>[] observers = [];
    private T current = initial;
    private int version;
    private Action<T>? set;
    private Action<Func<T, T>>? update;

    public T Value
    {
        get
        {
            lock (gate) return current;
        }
        set
        {
            lock (gate) Write(value);
        }
    }

    // Stable delegates, so they can be passed as props without breaking equality.
    public Action<T> Set => set ??= value => Value = value;
    public Action<Func<T, T>> Update => update ??= Apply;

    public void Deconstruct(out T value, out Action<T> set) => (value, set) = (Value, Set);

    public void Deconstruct(out T value, out Action<T> set, out Action<Func<T, T>> update) => (value, set, update) = (Value, Set, Update);

    public IDisposable Subscribe(IObserver<T> observer)
    {
        lock (gate)
        {
            observers = [.. observers, observer];
            observer.OnNext(current);
        }
        return new Subscription(this, observer);
    }

    // Applies the change to the latest value, so several updates build on each other.
    private void Apply(Func<T, T> change)
    {
        lock (gate) Write(change(current));
    }

    // Notifies under the lock so concurrent writers cannot deliver values out of order. A write from inside an observer supersedes the rest of the outer notification.
    private void Write(T next)
    {
        if (EqualityComparer<T>.Default.Equals(current, next)) return;
        current = next;
        var written = ++version;
        foreach (var observer in observers)
        {
            if (version != written) return;
            observer.OnNext(next);
        }
    }

    private void Unsubscribe(IObserver<T> observer)
    {
        lock (gate) observers = [.. observers.Where(o => o != observer)];
    }

    private sealed class Subscription(Signal<T> signal, IObserver<T> observer) : IDisposable
    {
        public void Dispose() => signal.Unsubscribe(observer);
    }
}

public closed record AsyncState<T>;

// Nothing loaded yet.
public sealed record Loading<T> : AsyncState<T>;

// Keeps the value while a newer load runs, IsReloading tells whether one does.
public sealed record Loaded<T>(T Value, bool IsReloading = false) : AsyncState<T>;

public sealed record Failed<T>(Exception Error) : AsyncState<T>;

// Starting a load cancels the running one, and results of cancelled loads are dropped.
public sealed class AsyncValue<T> : IReadOnlySignal<AsyncState<T>>
{
    private readonly Signal<AsyncState<T>> state = new(new Loading<T>());
    private CancellationTokenSource? running;
    private Func<CancellationToken, Task<T>>? lastLoad;

    public AsyncState<T> Value => state.Value;

    public async Task Load(Func<CancellationToken, Task<T>> load)
    {
        // not disposed: a newer load may still cancel it, and without timers there is nothing to release
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref running, cts)?.Cancel();
        lastLoad = load;
        state.Update(current => current is Loaded<T> loaded ? loaded with { IsReloading = true } : new Loading<T>());
        try
        {
            var result = await load(cts.Token);
            if (!cts.IsCancellationRequested) state.Value = new Loaded<T>(result);
        }
        catch (Exception e)
        {
            if (!cts.IsCancellationRequested) state.Value = new Failed<T>(e);
        }
        finally
        {
            Interlocked.CompareExchange(ref running, null, cts);
        }
    }

    public Task Reload() => Load(lastLoad ?? throw new InvalidOperationException("Load has not been called yet"));

    public void Cancel()
    {
        Interlocked.Exchange(ref running, null)?.Cancel();
        state.Update(current => current is Loaded<T> { IsReloading: true } loaded ? loaded with { IsReloading = false } : current);
    }

    public IDisposable Subscribe(IObserver<AsyncState<T>> observer) => state.Subscribe(observer);
}
