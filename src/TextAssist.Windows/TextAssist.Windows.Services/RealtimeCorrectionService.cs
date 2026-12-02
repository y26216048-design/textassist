using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

/// <summary>Returns spelling immediately; coalesces expensive checks in one worker.</summary>
public sealed class RealtimeCorrectionService(ITextCorrectionService fast, ITextCorrectionService grammar,
    TimeSpan? backgroundTimeout = null) : ITextCorrectionService, IDisposable
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<CorrectionRequest, CorrectionResult> _cache = new();
    private readonly Queue<CorrectionRequest> _order = new();
    private readonly Dictionary<CorrectionRequest, (CorrectionResult Result, long At)> _fastCache = new();
    private readonly Queue<CorrectionRequest> _fastOrder = new();
    private CorrectionRequest? _latest, _checking;
    private CancellationTokenSource? _active;
    private bool _running;
    private int _generation;
    private long _completed, _failed, _timedOut, _deferred, _superseded, _lastMilliseconds, _fastMilliseconds, _fastHits;

    public event Action? Ready;
    public bool HasPending { get { lock (_gate) return _running; } }
    public object Health
    {
        get
        {
            lock (_gate) return new
            {
                Pending = _running, Cached = _cache.Count, FastCached = _fastCache.Count,
                Completed = _completed, Failed = _failed, TimedOut = _timedOut, Deferred = _deferred,
                Superseded = _superseded, LastMilliseconds = _lastMilliseconds,
                FastMilliseconds = _fastMilliseconds, FastCacheHits = _fastHits
            };
        }
    }

    public async Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CorrectionResult basic = null;
        int generation;
        lock (_gate)
        {
            generation = _generation;
            if (_fastCache.TryGetValue(request, out var saved) && Environment.TickCount64 - saved.At < 30000)
            {
                basic = saved.Result;
                _fastHits++;
            }
        }
        if (basic == null)
        {
            long started = Stopwatch.GetTimestamp();
            basic = await fast.CorrectAsync(request, cancellationToken).ConfigureAwait(false);
            Interlocked.Exchange(ref _fastMilliseconds, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            lock (_gate)
            {
                if (!_stop.IsCancellationRequested && generation == _generation)
                {
                    if (!_fastCache.ContainsKey(request)) _fastOrder.Enqueue(request);
                    _fastCache[request] = (basic, Environment.TickCount64);
                    while (_fastOrder.Count > 16) _fastCache.Remove(_fastOrder.Dequeue());
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = request with { Text = basic.Text };
        lock (_gate)
        {
            if (_stop.IsCancellationRequested || generation != _generation) return basic;
            if (_cache.TryGetValue(normalized, out var saved))
                return saved with { Suggestion = saved.Suggestion ?? (saved.Text == basic.Text ? basic.Suggestion : null) };
            if (_checking == normalized) return basic;
            _latest = normalized;
            // Cancel obsolete inference/HTTP work, rather than queueing behind it.
            _active?.Cancel();
            if (!_running)
            {
                _running = true;
                _ = Task.Run(WorkAsync);
            }
        }
        return basic;
    }

    private async Task WorkAsync()
    {
        CorrectionRequest? retried = null;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await Task.Delay(retried == null ? 100 : 400, _stop.Token).ConfigureAwait(false);
                CorrectionRequest input;
                int generation;
                CancellationTokenSource active;
                lock (_gate)
                {
                    if (_latest == null) break;
                    input = _checking = _latest;
                    _latest = null;
                    generation = _generation;
                    active = _active = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                }
                CorrectionResult? result = null;
                long started = Stopwatch.GetTimestamp();
                try
                {
                    active.CancelAfter(backgroundTimeout ?? TimeSpan.FromMilliseconds(Math.Clamp(2500 + input.Text.Length * 12, 4000, 10000)));
                    result = await grammar.CorrectAsync(input, active.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (!_stop.IsCancellationRequested)
                    {
                        lock (_gate)
                        {
                            if (_latest != null || generation != _generation) _superseded++;
                            else _timedOut++;
                        }
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException)
                {
                    Interlocked.Increment(ref _failed);
                }
                Interlocked.Exchange(ref _lastMilliseconds, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                bool notify = false;
                lock (_gate)
                {
                    bool current = !active.IsCancellationRequested && generation == _generation && !_stop.IsCancellationRequested;
                    bool complete = result?.IsComplete == true;
                    if (result != null && !complete) _deferred++;
                    if (current && complete)
                    {
                        if (!_cache.ContainsKey(input)) _order.Enqueue(input);
                        _cache[input] = result;
                        while (_order.Count > 8) _cache.Remove(_order.Dequeue());
                        _completed++;
                        notify = result.Text != input.Text || result.Suggestion != null;
                    }
                    if (!complete && generation == _generation && !_stop.IsCancellationRequested && _latest == null && retried != input)
                    {
                        _latest = input;
                        retried = input;
                    }
                    _checking = null;
                    _active = null;
                }
                active.Dispose();
                if (notify) Ready?.Invoke();
                lock (_gate) if (_latest == null) break;
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        finally
        {
            lock (_gate)
            {
                _running = false;
                _checking = null;
                _active?.Dispose();
                _active = null;
                if (_latest != null && !_stop.IsCancellationRequested)
                {
                    _running = true;
                    _ = Task.Run(WorkAsync);
                }
            }
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _generation++;
            _cache.Clear(); _order.Clear(); _fastCache.Clear(); _fastOrder.Clear();
            _latest = _latest ?? _checking;
            _checking = null;
            _active?.Cancel();
        }
        Ready?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stop.Cancel();
            _generation++;
            _cache.Clear(); _order.Clear(); _fastCache.Clear(); _fastOrder.Clear();
            _latest = null;
            _active?.Cancel();
        }
    }
}
