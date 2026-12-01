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

    public void Update(Func<T, T> update)
    {
        lock (gate) Write(update(current));
    }

    public IDisposable Subscribe(IObserver<T> observer)
    {
        lock (gate)
        {
            observers = [.. observers, observer];
            observer.OnNext(current);
        }
        return new Subscription(this, observer);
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

// Keeps the previous value while a load runs. Starting a load cancels the running one, and results of cancelled loads are dropped.
public sealed class AsyncValue<T>(T initial) : IReadOnlySignal<T>
{
    private readonly Signal<T> current = new(initial);
    private readonly Signal<bool> isPending = new(false);
    private readonly Signal<Exception?> error = new(null);
    private CancellationTokenSource? running;
    private Func<CancellationToken, Task<T>>? lastLoad;

    public T Value
    {
        get => current.Value;
        set => current.Value = value;
    }

    public IReadOnlySignal<bool> IsPending => isPending;
    public IReadOnlySignal<Exception?> Error => error;

    public async Task Load(Func<CancellationToken, Task<T>> load)
    {
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref running, cts)?.Cancel();
        lastLoad = load;
        isPending.Value = true;
        try
        {
            var result = await load(cts.Token);
            if (cts.IsCancellationRequested) return;
            error.Value = null;
            current.Value = result;
        }
        catch (Exception e)
        {
            if (!cts.IsCancellationRequested) error.Value = e;
        }
        finally
        {
            if (Interlocked.CompareExchange(ref running, null, cts) == cts) isPending.Value = false;
        }
    }

    public Task Reload() => Load(lastLoad ?? throw new InvalidOperationException("Load has not been called yet"));

    public void Cancel()
    {
        Interlocked.Exchange(ref running, null)?.Cancel();
        isPending.Value = false;
    }

    public IDisposable Subscribe(IObserver<T> observer) => current.Subscribe(observer);

    internal void MarkPending() => isPending.Value = true;
}
