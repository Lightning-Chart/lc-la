using LightningChart.LA.Api;
using LightningChart.LA.WebView;

namespace MauiHeatmaps;

public sealed class MainPage : ContentPage, IAsyncDisposable
{
    private const int DataSampleSize = 1024;
    private const int HistoricalColumns = 9000;
    private const int ColumnsPerBatch = 10;
    private const int UpdatesPerSecond = 30;
    private const double ColumnStep = 1d / (ColumnsPerBatch * UpdatesPerSecond);
    private const double ColumnStepMs = ColumnStep * 1000;
    private const double ViewMs = 10 * 1000;

    private readonly WebView _scrollingView = new();
    private readonly WebView _staticView = new();
    private readonly CancellationTokenSource _lifetime = new();
    private WebViewTransport? _scrollingTransport;
    private WebViewTransport? _staticTransport;
    private LclaContext? _scrollingContext;
    private LclaContext? _staticContext;
    private LclaChart? _scrollingChart;
    private LclaChart? _staticChart;

    private double? _tFirstSample;
    private float[][] _recording = [];
    private double _recordingStartMs;
    private Task _streamTask = Task.CompletedTask;
    private bool _initializing;
    private bool _creatingScrollingChart;
    private bool _creatingStaticChart;
    private bool _disposed;

    public MainPage()
    {
        Title = "Heatmaps";
        BackgroundColor = Color.FromArgb("#181818");
        var layout = new Grid
        {
            RowSpacing = 8,
            RowDefinitions = [ new() { Height = GridLength.Star }, new() { Height = GridLength.Star } ],
        };
        layout.Add(_scrollingView, 0, 0);
        layout.Add(_staticView, 0, 1);
        Content = layout;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _scrollingView.Navigated += OnNavigated;
        _staticView.Navigated += OnNavigated;
    }

    private async void OnLoaded(object? sender, EventArgs args)
    {
        if (_initializing || _disposed) return;
        _initializing = true;

        try
        {
            var token = _lifetime.Token;
            _scrollingTransport = await WebViewTransport.StartAsync(token);
            _staticTransport = await WebViewTransport.StartAsync(token);
            _recording = await Task.Run(() => CreateSamples(0, HistoricalColumns, token), token);
            _recordingStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() 
                - _recording.Length * ColumnStepMs;
            token.ThrowIfCancellationRequested();
            _scrollingView.Source = _scrollingTransport.Uri.AbsoluteUri;
            _staticView.Source = _staticTransport.Uri.AbsoluteUri;
        }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception exception) { ShowError(exception); }
    }

    private async void OnNavigated(object? sender, WebNavigatedEventArgs args)
    {
        if (_disposed) return;

        var scrolling = ReferenceEquals(sender, _scrollingView);
        var transport = scrolling ? _scrollingTransport : _staticTransport;

        if (transport is null ||
            !Uri.TryCreate(args.Url, UriKind.Absolute, out var uri) ||
            Uri.Compare(
                uri,
                transport.Uri,
                UriComponents.SchemeAndServer | UriComponents.Path,
                UriFormat.Unescaped,
                StringComparison.OrdinalIgnoreCase) != 0)
        {
            return;
        }

        if (scrolling)
        {
            if (_creatingScrollingChart) return;
            _creatingScrollingChart = true;
        }
        else
        {
            if (_creatingStaticChart) return;
            _creatingStaticChart = true;
        }

        try
        {
            var licenseKey = Environment.GetEnvironmentVariable("LCJS_LICENSE_KEY")
                ?? throw new InvalidOperationException("Set LCJS_LICENSE_KEY before starting the example.");

            var context = new LclaContext(transport, new LclaLicense { Key = licenseKey });
            context.ErrorOccurred += (_, eventArgs) => ShowError(eventArgs.Exception);

            if (scrolling)
            {
                _scrollingContext = context;

                _scrollingChart = await context.CreateChartAsync(new XYChartConfig
                {
                    ContainerId = "lcla-root",
                    Title = "Scrolling heatmap",
                    Axes =
                    [
                        new AxisConfig
                        {
                            Axis = AxisTarget.X,
                            Title = "Time",
                            TickStrategy = TickStrategy.DateTime,
                            ScrollStrategy = ScrollStrategy.Scrolling,
                            DefaultInterval = new AxisDefaultIntervalConfig { Length = ViewMs },
                        },
                        new AxisConfig
                        {
                            Axis = AxisTarget.Y,
                            Title = "Frequency",
                            Interval = new AxisIntervalConfig { Start = 0, End = DataSampleSize },
                        },
                    ],
                    Series =
                    [
                        new ScrollingHeatmapSeriesConfig
                        {
                            Id = "scrolling-heatmap",
                            Name = "Series",
                            Resolution = DataSampleSize,
                            Step = new PointConfig { X = ColumnStepMs, Y = 1 },
                            DataCleaning = new DataCleaningConfig { MinDataPointCount = 1000 },
                            Palette = new PaletteConfig
                            {
                                Steps =
                                [
                                    new PaletteStepConfig { Value = 0, Color = "#101020" },
                                    new PaletteStepConfig { Value = 15, Color = "#2030A0" },
                                    new PaletteStepConfig { Value = 30, Color = "#00BFFF" },
                                    new PaletteStepConfig { Value = 45, Color = "#00D080" },
                                    new PaletteStepConfig { Value = 60, Color = "#FFE040" },
                                    new PaletteStepConfig { Value = 75, Color = "#FF4020" },
                                ],
                                Interpolate = true,
                            }
                        },
                    ],
                }, _lifetime.Token);

                var token = _lifetime.Token;
                token.ThrowIfCancellationRequested();

                _streamTask = Task.Run(() => StreamAsync(token));
            }
            else
            {
                _staticContext = context;
                var token = _lifetime.Token;

                _staticChart = await context.CreateChartAsync(new XYChartConfig
                {
                    ContainerId = "lcla-root",
                    Title = "Static heatmap",
                    Axes =
                    [
                        new AxisConfig
                        {
                            Axis = AxisTarget.X,
                            Title = "Time",
                            TickStrategy = TickStrategy.DateTime,
                            Interval = new AxisIntervalConfig
                            {
                                Start = _recordingStartMs,
                                End = _recordingStartMs + HistoricalColumns * ColumnStepMs,
                            },
                        },
                        new AxisConfig
                        {
                            Axis = AxisTarget.Y,
                            Title = "Frequency",
                            Interval = new AxisIntervalConfig
                            {
                                Start = 0,
                                End = DataSampleSize,
                            },
                        },
                    ],
                    Series =
                    [
                        new HeatmapSeriesConfig
                        {
                            Id = "static-heatmap",
                            Name = "Series",
                            Columns = HistoricalColumns,
                            Rows = DataSampleSize,
                            Start = new PointConfig { X = _recordingStartMs, Y = 0 },
                            Step = new PointConfig { X = ColumnStepMs, Y = 1 },
                            Palette = new PaletteConfig
                            {
                                Steps =
                                [
                                    new PaletteStepConfig { Value = 0, Color = "#101020" },
                                    new PaletteStepConfig { Value = 15, Color = "#2030A0" },
                                    new PaletteStepConfig { Value = 30, Color = "#00BFFF" },
                                    new PaletteStepConfig { Value = 45, Color = "#00D080" },
                                    new PaletteStepConfig { Value = 60, Color = "#FFE040" },
                                    new PaletteStepConfig { Value = 75, Color = "#FF4020" },
                                ],
                                Interpolate = true,
                            },
                        },
                    ],
                }, token);

                var values = await Task.Run(() =>
                {
                    var matrix = new float[HistoricalColumns * DataSampleSize];

                    // Column-major order: each complete column follows the previous one.
                    for (var column = 0; column < _recording.Length; column++)
                    {
                        token.ThrowIfCancellationRequested();
                        Array.Copy(
                            _recording[column], 0,
                            matrix, column * DataSampleSize,
                            DataSampleSize);
                    }

                    return matrix;
                }, token);

                token.ThrowIfCancellationRequested();

                _staticChart.SetMatrixData(new SetMatrixDataOptions
                {
                    SeriesId = "static-heatmap",
                    Values = values,
                });
            }
        }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception exception) { ShowError(exception); }
    }

    private void HandleIncomingData(double timestamp, IReadOnlyList<float[]> samples)
    {
        if (_tFirstSample is null)
        {
            _tFirstSample = timestamp;

            _scrollingChart!.Update(new UpdateXYChartConfig
            {
                Series =
                [
                    new UpdateScrollingHeatmapSeriesConfig
                    {
                        Id = "scrolling-heatmap",
                        Start = new PointConfig { X = timestamp, Y = 0 },
                    },
                ],
            });
        }

        var sampleIndex = (int)Math.Round(
            (timestamp - _tFirstSample.Value) / ColumnStepMs,
            MidpointRounding.AwayFromZero);

        _scrollingChart!.AppendMatrixData(new AppendMatrixDataOptions
        {
            SeriesId = "scrolling-heatmap",
            ISample = sampleIndex,
            Samples = samples,
        });
    }

    private static float[][] CreateSamples(
        long firstColumn,
        int count,
        CancellationToken cancellationToken)
    {
        var samples = new float[count][];

        for (var column = 0; column < count; column++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var time = (firstColumn + column) * ColumnStep;
            var phase = 2 * Math.PI * time / 30;
            var center1 = 240 + 90 * Math.Sin(phase);
            var center2 = 690 + 110 * Math.Cos(2 * phase);
            var values = new float[DataSampleSize];

            for (var bin = 0; bin < DataSampleSize; bin++)
            {
                var distance1 = (bin - center1) / 35;
                var distance2 = (bin - center2) / 55;
                var background = Math.Sin(bin * 0.02 + phase);

                values[bin] = (float)(
                    5 +
                    60 * Math.Exp(-0.5 * distance1 * distance1) +
                    30 * Math.Exp(-0.5 * distance2 * distance2) +
                    5 * background * background);
            }

            samples[column] = values;
        }

        return samples;
    }

    private async Task StreamAsync(CancellationToken cancellationToken)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long nextSample = 0;

        try
        {
            while (nextSample < _recording.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var availableSamples = (long)(
                    clock.Elapsed.TotalMilliseconds / ColumnStepMs);
                var batchCount = (availableSamples - nextSample) / ColumnsPerBatch;

                if (batchCount == 0)
                {
                    // Wait until the next complete batch is due.
                    var nextBatchTimeMs = (nextSample + ColumnsPerBatch) * ColumnStepMs;
                    var remainingMs = nextBatchTimeMs - clock.Elapsed.TotalMilliseconds;

                    await Task.Delay(
                        TimeSpan.FromMilliseconds(Math.Max(1, remainingMs)),
                        cancellationToken);
                    continue;
                }

                var firstColumn = (int)nextSample;
                var sampleCount = (int)Math.Min(batchCount * ColumnsPerBatch, _recording.Length - firstColumn);
                var timestamp = _recordingStartMs + nextSample * ColumnStepMs;
                var samples = new ArraySegment<float[]>(_recording, firstColumn, sampleCount);

                cancellationToken.ThrowIfCancellationRequested();
                HandleIncomingData(timestamp, samples);
                nextSample += sampleCount;
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) { ShowError(exception); }
    }

    private void ShowError(Exception exception)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (!_disposed)
                await DisplayAlertAsync("Chart error", exception.Message, "OK");
        });
    }

    private async void OnUnloaded(object? sender, EventArgs args)
    {
        try
        {
            await DisposeAsync();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        _scrollingView.Navigated -= OnNavigated;
        _staticView.Navigated -= OnNavigated;

        _lifetime.Cancel();
        await _streamTask;

        if (_scrollingChart is not null)
            await _scrollingChart.DisposeAsync();
        if (_staticChart is not null)
            await _staticChart.DisposeAsync();

        if (_scrollingContext is not null)
            await _scrollingContext.DisposeAsync();
        if (_staticContext is not null)
            await _staticContext.DisposeAsync();

        if (_scrollingTransport is not null)
            await _scrollingTransport.DisposeAsync();
        if (_staticTransport is not null)
            await _staticTransport.DisposeAsync();

        _lifetime.Dispose();
    }
}