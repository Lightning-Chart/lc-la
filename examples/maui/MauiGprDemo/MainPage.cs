using System.Diagnostics;
using LightningChart.LA.Api;
using LightningChart.LA.WebView;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.ApplicationModel;

namespace MauiGprDemo;

public sealed class MainPage : ContentPage, IAsyncDisposable
{
    private const int TraceCount = 2048;
    private const int SamplesPerTrace = 2048;
    private const int VisibleTraceCount = 1200;
    private const int RedrawBatchSize = 128;
    private const double DurationNs = 512;
    private const double SampleIntervalNs = DurationNs / SamplesPerTrace;
    private const double Velocity = 0.0414;
    private const string HeatmapId = "radar-heatmap";
    private const string TraceDataSetId = "radar";
    private static readonly int[] ReplayRates = [10, 25, 50, 100, 200];
    // Data colors
    private const string NegativeColor = "#000000";
    private const string NeutralColor = "#808080";
    private const string PositiveColor = "#FFFFFF";
    private const string WaveformColor = "#8b3c73";
    private const string ReferenceColor = "#8999A6";
    // Theme colors
    private static readonly (Color Light, Color Dark) PageBackground =
        (Color.FromArgb("#F4F6F8"), Color.FromArgb("#181817"));
    private static readonly (Color Light, Color Dark) Surface =
        (Colors.White, Color.FromArgb("#252523"));
    private static readonly (Color Light, Color Dark) Ink =
        (Color.FromArgb("#172B3A"), Color.FromArgb("#F5F2EC"));
    private static readonly (Color Light, Color Dark) Muted =
        (Color.FromArgb("#4D6473"), Color.FromArgb("#B9B5AD"));
    private static readonly (Color Light, Color Dark) Outline =
        (Color.FromArgb("#D5DFE5"), Color.FromArgb("#56534C"));
    private static readonly (Color Light, Color Dark) Accent =
        (Color.FromArgb("#006B6B"), Color.FromArgb("#F0B55A"));
    private static readonly (Color Light, Color Dark) ErrorColor =
        (Color.FromArgb("#A52B24"), Color.FromArgb("#FFA99F"));

    private readonly Label _status = TextLabel("Loading synthetic radar capture…");
    private readonly Label _traceLabel = TextLabel("Trace waveform", 16, bold: true);
    private readonly Label _settingsMessage = TextLabel("");
    private readonly VerticalStackLayout _settingsInputs = new() { Spacing = 8 };
    private readonly Button _loadButton;
    private readonly Button _replayButton;
    private readonly Button _resetButton;
    private readonly Button _applyButton;

    private readonly double[] _traceTime = Enumerable.Range(0, SamplesPerTrace)
        .Select(index => index * SampleIntervalNs)
        .ToArray();

    private readonly double[] _zeroReference = new double[SamplesPerTrace];
    private readonly WebView _overviewView = new() { BackgroundColor = Surface.Light };
    private readonly WebView _traceView = new() { BackgroundColor = Surface.Light };
    private readonly CancellationTokenSource _lifetime = new();

    private WebViewTransport? _overviewTransport;
    private WebViewTransport? _traceTransport;
    private LclaContext? _overviewContext;
    private LclaContext? _traceContext;
    private LclaChart? _overviewChart;
    private LclaChart? _traceChart;
    private float[]? _capture;
    private float[][]? _processed;
    private CancellationTokenSource? _replayCancellation;
    private Task? _replayTask;
    private static readonly Settings DefaultSettings = new(512, 0, 25, 150, 1, 100);
    private Settings _applied = DefaultSettings;
    private Settings _pending;
    private bool ChartsReady => _overviewChart is not null && _traceChart is not null;
    private bool _busy;
    private bool _disposed;
    private bool _replaying;
    private bool _compact;
    private int _nextTrace;

    public MainPage()
    {
        Title = "GPR Profile";
        if (Application.Current is { } app)
            app.UserAppTheme = AppTheme.Light;
        this.SetAppThemeColor(BackgroundColorProperty, PageBackground.Light, PageBackground.Dark);
        _pending = _applied;
        _loadButton = ActionButton("Show full capture", LoadCaptureAsync);
        _replayButton = ActionButton("Replay", ToggleReplayAsync, primary: true);
        _resetButton = ActionButton("Reset replay", ResetReplayAsync);
        _applyButton = ActionButton("Apply settings", ApplySettingsAsync, primary: true);

        _overviewView.Navigated += OnOverviewNavigated;
        _traceView.Navigated += OnTraceNavigated;

        Content = BuildLayout();
        UpdateControls();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private Grid BuildLayout()
    {
        var title = TextLabel("GPR Profile", 22, bold: true);
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);

        var header = new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                title,
                TextLabel("Simulated capture · 2,048 traces · 512 ns time window", 12, color: Muted),
            },
        };

        var settingsScroll = new ScrollView
        {
            HeightRequest = 115,
            Content = _settingsInputs,
        };

        var settingsContent = new Grid
        {
            RowSpacing = 8,
            RowDefinitions =
            [
                new() { Height = GridLength.Auto },
                new() { Height = GridLength.Star },
                new() { Height = GridLength.Auto },
                new() { Height = GridLength.Auto },
            ],
        };
        settingsContent.Add(TextLabel("Display settings", 15, bold: true), 0, 0);
        settingsContent.Add(settingsScroll, 0, 1);
        settingsContent.Add(_settingsMessage, 0, 2);
        settingsContent.Add(_applyButton, 0, 3);
        var settingsPanel = Card(settingsContent);
        var settingsButton = StyledButton("Hide settings");
        var themeSwitch = new Microsoft.Maui.Controls.Switch { IsToggled = false };
        SemanticProperties.SetDescription(themeSwitch, "Dark mode");

        themeSwitch.Toggled += (_, args) =>
        {
            if (Application.Current is not { } app) return;
            app.UserAppTheme = args.Value ? AppTheme.Dark : AppTheme.Light;
        };

        var themeControl = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                TextLabel("☼", 16),
                themeSwitch,
                TextLabel("☾", 16),
            },
        };
        var toolbar = new FlexLayout
        {
            Wrap = FlexWrap.Wrap,
            AlignItems = FlexAlignItems.Center,
        };

        foreach (var control in new View[] { _replayButton, _resetButton, _loadButton, settingsButton, themeControl })
        {
            control.Margin = new Thickness(0, 0, 8, 4);
            toolbar.Children.Add(control);
        }

        BuildSettingsInputs();

        SemanticProperties.SetHeadingLevel(_traceLabel, SemanticHeadingLevel.Level2);

        var charts = new Grid
        {
            RowSpacing = 10,
            RowDefinitions =
            [
                new() { Height = new GridLength(2.4, GridUnitType.Star) },
                new() { Height = GridLength.Star },
            ],
        };

        charts.Add(ChartCard(null, _overviewView), 0, 0);
        charts.Add(ChartCard(_traceLabel, _traceView), 0, 1);
        _status.MaxLines = 2;
        _status.LineBreakMode = LineBreakMode.TailTruncation;
        _status.SetAppThemeColor(Label.TextColorProperty, Muted.Light, Muted.Dark);

        var layout = new Grid
        {
            Padding = new Thickness(16),
            RowSpacing = 8,
            ColumnDefinitions =
            [
                new() { Width = GridLength.Star },
                new() { Width = new GridLength(0) },
            ],
            RowDefinitions =
            [
                new() { Height = GridLength.Auto },
                new() { Height = GridLength.Auto },
                new() { Height = GridLength.Star },
                new() { Height = GridLength.Auto },
                new() { Height = GridLength.Auto },
            ],
        };

        layout.Add(header, 0, 0);
        layout.Add(toolbar, 0, 1);
        layout.Add(charts, 0, 2);
        layout.Add(settingsPanel, 0, 3);
        layout.Add(_status, 0, 4);
        Grid.SetColumnSpan(header, 2);
        Grid.SetColumnSpan(toolbar, 2);
        Grid.SetColumnSpan(charts, 2);
        Grid.SetColumnSpan(settingsPanel, 2);
        Grid.SetColumnSpan(_status, 2);

        void UpdateSettingsPlacement()
        {
            var showSidebar = settingsPanel.IsVisible && Width >= 600;
            layout.ColumnDefinitions[1].Width = new GridLength(showSidebar ? 235 : 0);
            layout.ColumnSpacing = showSidebar ? 8 : 0;
            Grid.SetColumnSpan(charts, showSidebar ? 1 : 2);
            Grid.SetColumn(settingsPanel, showSidebar ? 1 : 0);
            Grid.SetRow(settingsPanel, showSidebar ? 2 : 3);
            Grid.SetColumnSpan(settingsPanel, showSidebar ? 1 : 2);
            settingsScroll.HeightRequest = showSidebar ? -1 : 115;
        }

        settingsButton.Clicked += (_, _) =>
        {
            settingsPanel.IsVisible = !settingsPanel.IsVisible;
            settingsButton.Text = settingsPanel.IsVisible ? "Hide settings" : "Show settings";
            SemanticProperties.SetDescription(settingsButton, settingsButton.Text);
            UpdateSettingsPlacement();
        };

        SizeChanged += (_, _) =>
        {
            if (_disposed || Width <= 0 || Height <= 0) return;
            UpdateSettingsPlacement();
            var compact = Width < 650 || Height < 600;
            if (_compact == compact) return;
            _compact = compact;
            layout.Padding = new Thickness(compact ? 8 : 16);
            layout.RowSpacing = compact ? 4 : 8;
            title.FontSize = compact ? 18 : 22;
            _resetButton.Text = compact ? "Reset" : "Reset replay";
            UpdateAxisTitles();
        };

        return layout;
    }

    private void BuildSettingsInputs()
    {
        _settingsInputs.Add(StepperRow("Range (ns)",
            () => _pending.RangeNs,
            value => _pending = _pending with { RangeNs = value },
            32, 32, 512));
        _settingsInputs.Add(StepperRow("Offset (ns)",
            () => _pending.OffsetNs,
            value => _pending = _pending with { OffsetNs = value },
            8, 0, 480));
        _settingsInputs.Add(StepperRow("HP filter (MHz)",
            () => _pending.HighPassMHz,
            value => _pending = _pending with { HighPassMHz = value },
            5, 0, 450));
        _settingsInputs.Add(StepperRow("LP filter (MHz)",
            () => _pending.LowPassMHz,
            value => _pending = _pending with { LowPassMHz = value },
            10, 10, 500));

        var rate = new Picker();
        rate.SetAppThemeColor(Picker.TextColorProperty, Ink.Light, Ink.Dark);
        rate.SetAppThemeColor(BackgroundColorProperty, Surface.Light, Surface.Dark);
        foreach (var value in ReplayRates)
            rate.Items.Add(value.ToString());

        rate.SelectedIndex = Array.IndexOf(ReplayRates, _pending.TracesPerSecond);
        SemanticProperties.SetDescription(rate, "Replay speed in traces per second");
        rate.SelectedIndexChanged += (_, _) =>
        {
            if (rate.SelectedIndex < 0) return;
            _pending = _pending with { TracesPerSecond = ReplayRates[rate.SelectedIndex] };
            UpdateControls();
        };

        var gainLabel = TextLabel($"Amplitude gain: {_pending.Gain:0.00}×");
        var gainSlider = new Slider
        {
            Minimum = 0.5,
            Maximum = 4,
            Value = _pending.Gain,
        };

        SemanticProperties.SetDescription(gainSlider, "Amplitude gain");
        gainSlider.ValueChanged += (_, args) =>
        {
            _pending = _pending with { Gain = args.NewValue };
            gainLabel.Text = $"Amplitude gain: {args.NewValue:0.00}×";
            UpdateControls();
        };

        _settingsInputs.Add(TextLabel("Replay speed (traces/s)"));
        _settingsInputs.Add(rate);
        _settingsInputs.Add(gainLabel);
        _settingsInputs.Add(gainSlider);
        _settingsInputs.Add(new VerticalStackLayout
        {
            WidthRequest = 184,
            HorizontalOptions = LayoutOptions.Start,
            Spacing = 2,
            Children =
            {
                TextLabel("Radargram amplitude", 11, color: Muted),
                BuildAmplitudeScale(),
            },
        });
    }

    private static Border ChartCard(Label? title, WebView webView)
    {
        var panel = new Grid { RowSpacing = 4 };

        if (title is not null)
        {
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.Add(title, 0, panel.RowDefinitions.Count - 1);
        }

        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Star });
        panel.Add(webView, 0, panel.RowDefinitions.Count - 1);

        return Card(panel);
    }

    private static View BuildAmplitudeScale()
    {
        var scaleBar = new BoxView
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(NegativeColor), 0f),
                    new GradientStop(Color.FromArgb(NeutralColor), 0.5f),
                    new GradientStop(Color.FromArgb(PositiveColor), 1f),
                },
            },
            HeightRequest = 8,
            Margin = new Thickness(0, 2, 0, 0),
        };

        var scale = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new(), new(), new()],
            RowDefinitions =
            [
                new() { Height = GridLength.Auto },
                new() { Height = GridLength.Auto },
            ],
        };

        scale.Add(scaleBar, 0, 0);
        Grid.SetColumnSpan(scaleBar, 3);
        var zero = TextLabel("0", 11, color: Muted);
        var positive = TextLabel("+0.6", 11, color: Muted);
        zero.HorizontalTextAlignment = TextAlignment.Center;
        positive.HorizontalTextAlignment = TextAlignment.End;
        scale.Add(TextLabel("−0.6", 11, color: Muted), 0, 1);
        scale.Add(zero, 1, 1);
        scale.Add(positive, 2, 1);

        return scale;
    }

    private static Border Card(View content)
    {
        var card = new Border
        {
            Content = content,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
            Padding = new Thickness(10),
        };
        card.SetAppThemeColor(BackgroundColorProperty, Surface.Light, Surface.Dark);
        card.SetAppTheme<Brush>(
            Border.StrokeProperty,
            new SolidColorBrush(Outline.Light),
            new SolidColorBrush(Outline.Dark));
        return card;
    }

    private static Label TextLabel(
        string text, double size = 12, bool bold = false,
        (Color Light, Color Dark)? color = null)
    {
        var label = new Label
        {
            Text = text,
            FontSize = size,
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            VerticalTextAlignment = TextAlignment.Center,
        };
        var colors = color ?? Ink;
        label.SetAppThemeColor(Label.TextColorProperty, colors.Light, colors.Dark);
        return label;
    }

    private static Button StyledButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            BorderWidth = 1,
            CornerRadius = 8,
            FontSize = 14,
            Padding = new Thickness(12, 4),
            MinimumHeightRequest = 44,
        };
        var background = primary ? Accent : Surface;
        var border = primary ? Accent : Outline;
        button.SetAppThemeColor(Button.TextColorProperty,
            primary ? Colors.White : Ink.Light,
            primary ? PageBackground.Dark : Ink.Dark);
        button.SetAppThemeColor(BackgroundColorProperty, background.Light, background.Dark);
        button.SetAppThemeColor(Button.BorderColorProperty, border.Light, border.Dark);
        return button;
    }

    private Button ActionButton(string caption, Func<Task> action, bool primary = false)
    {
        var button = StyledButton(caption, primary);
        SemanticProperties.SetDescription(button, caption);
        button.Clicked += async (_, _) => await RunActionAsync(action);
        return button;
    }

    private View StepperRow(
        string title, Func<double> get, Action<double> set,
        double step, double minimum, double maximum)
    {
        const double buttonSize = 44;
        var label = TextLabel(title, 11, color: Muted);
        label.HorizontalTextAlignment = TextAlignment.Center;
        label.LineBreakMode = LineBreakMode.WordWrap;
        var value = TextLabel(get().ToString("0"), 16, bold: true);
        value.HorizontalTextAlignment = TextAlignment.Center;

        Button Adjust(string caption, string action, double amount)
        {
            var button = StyledButton(caption);
            button.WidthRequest = buttonSize;
            button.HeightRequest = buttonSize;
            button.VerticalOptions = LayoutOptions.Center;
            button.Padding = new Thickness(0);
            SemanticProperties.SetDescription(button, $"{action} {title}");

            button.Clicked += (_, _) =>
            {
                set(Math.Clamp(get() + amount, minimum, maximum));
                value.Text = get().ToString("0");
                UpdateControls();
            };

            return button;
        }

        var row = new Grid
        {
            HorizontalOptions = LayoutOptions.Center,
            ColumnSpacing = 6,
            ColumnDefinitions =
            [
                new() { Width = buttonSize },
                new() { Width = 100 },
                new() { Width = buttonSize },
            ],
        };

        row.Add(Adjust("−", "Decrease", -step), 0);
        row.Add(new VerticalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            Children = { label, value },
        }, 1);
        row.Add(Adjust("+", "Increase", step), 2);
        return row;
    }

    private void UpdateControls()
    {
        var available = ChartsReady && !_busy && !_disposed;
        var hasChanges = _pending != _applied;
        var valid = _pending.HighPassMHz < _pending.LowPassMHz;
        _settingsInputs.IsEnabled = available;
        _loadButton.IsEnabled = available;
        _replayButton.IsEnabled = available;
        _resetButton.IsEnabled = available &&
            (_replaying || _nextTrace > 0 || hasChanges || _applied != DefaultSettings);
        _applyButton.IsEnabled = available && hasChanges && valid;
        _settingsMessage.Text = !valid
            ? "HP cutoff must be below LP cutoff."
            : hasChanges ? "Unapplied changes" : "";
        var colors = valid ? Muted : ErrorColor;
        _settingsMessage.SetAppThemeColor(Label.TextColorProperty, colors.Light, colors.Dark);
        _settingsMessage.IsVisible = _settingsMessage.Text.Length > 0;
        var caption = _replaying ? "Pause" : "Replay";
        _replayButton.Text = caption;
        SemanticProperties.SetDescription(_replayButton, caption);
    }

    private async void OnLoaded(object? sender, EventArgs args)
    {
        if (_disposed) return;
        Loaded -= OnLoaded;

        try
        {
            var token = _lifetime.Token;
            var settings = _applied;
            var data = await Task.Run(() =>
            {
                var capture = GenerateCapture(token);
                return (Capture: capture, Processed: Process(capture, settings, token));
            }, token);

            token.ThrowIfCancellationRequested();
            _capture = data.Capture;
            _processed = data.Processed;
            SetStatus("Connecting the charts…");

            _overviewTransport = await WebViewTransport.StartAsync(token);
            _traceTransport = await WebViewTransport.StartAsync(token);
            _overviewView.Source = _overviewTransport.Uri.AbsoluteUri;
            _traceView.Source = _traceTransport.Uri.AbsoluteUri;
        }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception exception) { ShowError(exception); }
    }

    private async void OnOverviewNavigated(object? sender, WebNavigatedEventArgs args) =>
        await CreatePanelAsync(true, args);

    private async void OnTraceNavigated(object? sender, WebNavigatedEventArgs args) =>
        await CreatePanelAsync(false, args);

    private async Task CreatePanelAsync(bool overview, WebNavigatedEventArgs args)
    {
        var transport = overview ? _overviewTransport : _traceTransport;
        if (_disposed || transport is null ||
            (overview ? _overviewContext is not null : _traceContext is not null))
            return;

        if (args.Result != WebNavigationResult.Success ||
            !Uri.TryCreate(args.Url, UriKind.Absolute, out var uri) ||
            Uri.Compare(uri, transport.Uri, UriComponents.SchemeAndServer | UriComponents.Path,
                UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
            return;

        try
        {
            var key = Environment.GetEnvironmentVariable("LCJS_LICENSE_KEY");
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("Set LCJS_LICENSE_KEY before starting the example.");

            var context = new LclaContext(transport, new LclaLicense
            {
                Key = key,
                Theme = LclaTheme.Light,
            });

            if (overview) _overviewContext = context;
            else _traceContext = context;

            context.ErrorOccurred += (_, eventArgs) =>
                MainThread.BeginInvokeOnMainThread(() => ShowError(eventArgs.Exception));

            if (overview)
            {
                _overviewChart = await context.CreateChartAsync(new XYChartConfig
                {
                    ContainerId = "lcla-root",
                    Title = "",
                    LegendVisible = false,
                    Axes =
                    [
                        new AxisConfig
                        {
                            Id = "depth",
                            Axis = AxisTarget.X,
                            Title = "Depth (m)",
                            Opposite = false,
                            Interval = new AxisIntervalConfig { Start = 0, End = DurationNs * Velocity / 2 },
                        },
                        new AxisConfig
                        {
                            Id = "time",
                            Axis = AxisTarget.X,
                            Title = "Time (ns)",
                            Opposite = true,
                            Interval = new AxisIntervalConfig { Start = 0, End = DurationNs },
                        },
                        new AxisConfig
                        {
                            Axis = AxisTarget.Y,
                            Title = "",
                            Opposite = true,
                            ScrollStrategy = ScrollStrategy.Scrolling,
                            DefaultInterval = new AxisDefaultIntervalConfig { Length = VisibleTraceCount },
                        },
                    ],
                    Series =
                    [
                        new ScrollingHeatmapSeriesConfig
                        {
                            Id = HeatmapId,
                            XAxisId = "depth",
                            Name = "GPR radargram",
                            Resolution = SamplesPerTrace,
                            ScrollDimension = ScrollDimension.Rows,
                            Start = new PointConfig { X = 0, Y = 0 },
                            Step = new PointConfig { X = SampleIntervalNs * Velocity / 2, Y = 1 },
                            Palette = new PaletteConfig
                            {
                                Steps =
                                [
                                    new PaletteStepConfig { Value = -0.6, Color = NegativeColor },
                                    new PaletteStepConfig { Value = 0, Color = NeutralColor },
                                    new PaletteStepConfig { Value = 0.6, Color = PositiveColor },
                                ],
                                Interpolate = true,
                            },
                        },
                    ],
                }, _lifetime.Token);
            }
            else
            {
                _traceChart = await context.CreateChartAsync(new XYChartConfig
                {
                    ContainerId = "lcla-root",
                    Title = "",
                    LegendVisible = false,
                    DataSets =
                    [
                        new DataSetConfig
                        {
                            Id = TraceDataSetId,
                            MaxSampleCount = SamplesPerTrace,
                            Columns =
                            [
                                new DataSetColumnConfig { Id = "time", DataPattern = DataPattern.Progressive },
                                new DataSetColumnConfig { Id = "amplitude" },
                                new DataSetColumnConfig { Id = "zero" },
                            ],
                        },
                    ],
                    Axes =
                    [
                        new AxisConfig
                        {
                            Axis = AxisTarget.X,
                            Title = _compact ? "" : "Time (ns)",
                            Interval = new AxisIntervalConfig { Start = 0, End = DurationNs },
                        },
                        new AxisConfig { Axis = AxisTarget.Y, Opposite = true },
                    ],
                    Series =
                    [
                        new LineSeriesConfig
                        {
                            Id = "zero-reference",
                            Name = "Zero",
                            DataSetId = TraceDataSetId,
                            X = "time",
                            Y = "zero",
                            Color = ReferenceColor,
                        },
                        new LineSeriesConfig
                        {
                            Id = "signal",
                            Name = "Trace amplitude",
                            DataSetId = TraceDataSetId,
                            X = "time",
                            Y = "amplitude",
                            Color = WaveformColor,
                        },
                    ],
                }, _lifetime.Token);
            }

            if (_disposed || !ChartsReady) return;
            UpdateAxisTitles();
            await RunActionAsync(ToggleReplayAsync);
        }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception exception) { ShowError(exception); }
    }

    private void UpdateAxisTitles()
    {
        _traceChart?.Update(new UpdateXYChartConfig
        {
            Axes =
            [
                new UpdateAxisConfig
                {
                    Axis = AxisTarget.X, Title = _compact ? "" : "Time (ns)"
                }
            ],
        });
    }

    private async Task RunActionAsync(Func<Task> action)
    {
        if (_busy || _disposed || !ChartsReady) return;
        _busy = true;
        UpdateControls();

        try { await action(); }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception exception) { ShowError(exception); }
        finally
        {
            _busy = false;
            if (!_disposed) UpdateControls();
        }
    }

    private async Task LoadCaptureAsync()
    {
        if (_processed is not { } processed) return;

        await StopReplayAsync();
        var token = _lifetime.Token;
        token.ThrowIfCancellationRequested();

        SetStatus("Loading capture…");
        ClearCapture();
        SetTraceInterval(0, processed.Length, followReplay: false);
        await DrawRowsAsync(processed, processed.Length, replaceExisting: false, token: token);
        _nextTrace = processed.Length;

        ApplyTimeWindow();
        ShowTrace(_nextTrace - 1);
        SetStatus($"Capture loaded · {_nextTrace:N0} traces");
    }

    private async Task ApplySettingsAsync()
    {
        var next = _pending;
        if (next == _applied || next.HighPassMHz >= next.LowPassMHz ||
            _capture is not { } capture)
            return;

        var rebuild = next.HighPassMHz != _applied.HighPassMHz ||
            next.LowPassMHz != _applied.LowPassMHz ||
            next.Gain != _applied.Gain;
        var windowChanged = next.RangeNs != _applied.RangeNs ||
            next.OffsetNs != _applied.OffsetNs;
        var resume = rebuild && _replaying;

        if (rebuild)
        {
            var token = _lifetime.Token;
            await StopReplayAsync();
            token.ThrowIfCancellationRequested();

            _settingsMessage.Text = "Applying settings…";

            var processed = await Task.Run(() => Process(capture, next, token), token);
            token.ThrowIfCancellationRequested();

            await DrawRowsAsync(processed, _nextTrace, replaceExisting: true, token: token);
            token.ThrowIfCancellationRequested();

            _processed = processed;
            if (_nextTrace > 0)
                ShowTrace(_nextTrace - 1);
        }

        _applied = next;

        if (windowChanged)
            ApplyTimeWindow();

        if (resume)
            StartReplay();
        else if (!_replaying)
            SetStatus("Settings applied.");
    }

    private void ApplyTimeWindow()
    {
        var start = Math.Clamp(_applied.OffsetNs, 0, DurationNs - SampleIntervalNs);
        var end = Math.Min(DurationNs, start + _applied.RangeNs);
        _overviewChart?.Update(new UpdateXYChartConfig
        {
            Axes =
            [
                new UpdateAxisConfig
                {
                    Id = "time",
                    Interval = new AxisIntervalConfig { Start = start, End = end },
                },
                new UpdateAxisConfig
                {
                    Id = "depth",
                    Interval = new AxisIntervalConfig
                    {
                        Start = start * Velocity / 2,
                        End = end * Velocity / 2,
                    },
                },
            ],
        });
        _traceChart?.Update(new UpdateXYChartConfig
        {
            Axes =
            [
                new UpdateAxisConfig
                {
                    Axis = AxisTarget.X,
                    Interval = new AxisIntervalConfig { Start = start, End = end },
                },
            ],
        });
    }

    private async Task DrawRowsAsync(
        float[][] samples, int count, bool replaceExisting, CancellationToken token)
    {
        for (var start = 0; start < count; start += RedrawBatchSize)
        {
            token.ThrowIfCancellationRequested();
            var end = Math.Min(start + RedrawBatchSize, count);
            AppendRows(samples, start, end, replaceExisting);

            if (end < count)
                await Task.Delay(1, token);
        }
    }

    private void AppendRows(float[][] samples, int start, int end, bool replaceExisting)
    {
        _overviewChart?.AppendMatrixData(new AppendMatrixDataOptions
        {
            SeriesId = HeatmapId,
            ISample = replaceExisting ? start : null,
            Samples = samples[start..end],
        });
    }

    private void ShowTrace(int index)
    {
        if (_traceChart is null || _processed is not { } samples) return;

        _traceChart.SetData(new SetDataOptions
        {
            DataSetId = TraceDataSetId,
            Columns = new Dictionary<string, double[]>
            {
                ["time"] = _traceTime,
                ["amplitude"] = Array.ConvertAll(samples[index], static sample => (double)sample),
                ["zero"] = _zeroReference,
            },
        });

        _traceLabel.Text = $"Trace {index + 1:N0} waveform";
    }

    private void SetTraceInterval(double start, double end, bool followReplay)
    {
        _overviewChart?.Update(new UpdateXYChartConfig
        {
            Axes =
            [
                new UpdateAxisConfig
                {
                    Axis = AxisTarget.Y,
                    Interval = new AxisIntervalConfig
                    {
                        Start = start,
                        End = end,
                        StopAxisAfter = !followReplay,
                    },
                },
            ],
        });
    }

    private async Task ToggleReplayAsync()
    {
        if (_replaying)
        {
            await StopReplayAsync();
            SetStatus($"Paused at trace {_nextTrace:N0} of {TraceCount:N0}.");
            return;
        }

        await StopReplayAsync();

        if (_nextTrace >= TraceCount)
            ClearCapture();

        SetTraceInterval(_nextTrace - VisibleTraceCount, _nextTrace, followReplay: true);
        StartReplay();
    }

    private void StartReplay()
    {
        _replayCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _replaying = true;
        SetStatus($"Replaying {_nextTrace:N0} / {TraceCount:N0} traces");
        _replayTask = ReplayAsync(_replayCancellation.Token);
    }

    private async Task ReplayAsync(CancellationToken token)
    {
        if (_processed is not { } processed) return;

        var clock = Stopwatch.StartNew();
        var previousSeconds = 0d;
        var pendingTraces = 0d;
        var nextStatusUpdate = 0d;

        try
        {
            while (_nextTrace < processed.Length)
            {
                // Batch display updates at roughly 30 Hz while preserving the replay rate.
                await Task.Delay(33, token);
                token.ThrowIfCancellationRequested();

                var now = clock.Elapsed.TotalSeconds;
                pendingTraces += (now - previousSeconds) * _applied.TracesPerSecond;
                previousSeconds = now;

                var count = (int)Math.Min(Math.Floor(pendingTraces), processed.Length - _nextTrace);
                count = Math.Min(count, RedrawBatchSize);
                if (count == 0) continue;

                AppendRows(processed, _nextTrace, _nextTrace + count, replaceExisting: false);
                _nextTrace += count;
                pendingTraces -= count;
                ShowTrace(_nextTrace - 1);
                if (now >= nextStatusUpdate)
                {
                    SetStatus($"Replaying {_nextTrace:N0} / {TraceCount:N0} traces");
                    nextStatusUpdate = now + 0.15;
                }
            }

            SetStatus("Replay complete.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) { ShowError(exception); }
        finally
        {
            _replaying = false;
            if (!_disposed) UpdateControls();
        }
    }

    private async Task StopReplayAsync()
    {
        var cancellation = _replayCancellation;
        var task = _replayTask;
        _replayCancellation = null;
        _replayTask = null;

        cancellation?.Cancel();
        if (task is not null) await task;
        cancellation?.Dispose();

        _replaying = false;
    }

    private async Task ResetReplayAsync()
    {
        await StopReplayAsync();
        ClearCapture();
        SetTraceInterval(0, VisibleTraceCount, followReplay: false);
        _pending = DefaultSettings;
        _settingsInputs.Children.Clear();
        BuildSettingsInputs();
        await ApplySettingsAsync();
        SetStatus("Replay and settings reset. Select Replay to start.");
    }

    private void ClearCapture()
    {
        _overviewChart?.ClearMatrixData(new ClearMatrixDataOptions { SeriesId = HeatmapId });
        _traceChart?.ClearData(new ClearDataOptions { DataSetId = TraceDataSetId });
        _nextTrace = 0;
        _traceLabel.Text = "Trace waveform";
    }

    private static float[] GenerateCapture(CancellationToken token)
    {
        const double targetDepth = 3.2;
        const double traceSpacing = 0.004;
        var samples = new float[TraceCount * SamplesPerTrace];

        for (var trace = 0; trace < TraceCount; trace++)
        {
            token.ThrowIfCancellationRequested();
            var phase = 2 * Math.PI * trace / 600;
            var layerTimeNs = 335 + 10 * Math.Sin(phase * 0.35);
            var shift = 0.4 * Math.Sin(phase);
            var offset = (trace - TraceCount / 2.0) * traceSpacing;
            var rangeSquared = targetDepth * targetDepth + offset * offset;
            var reflectionTimeNs = 2 * Math.Sqrt(rangeSquared) / Velocity;
            var reflectionStrength = 0.48 * targetDepth * targetDepth / rangeSquared;

            for (var sample = 0; sample < SamplesPerTrace; sample++)
            {
                var timeNs = sample * SampleIntervalNs;
                var position = timeNs - shift;
                var direct = Math.Exp(-timeNs / 50) *
                    (0.8 * Math.Sin(2 * Math.PI * position / 20) +
                     0.3 * Math.Sin(2 * Math.PI * position / 43));
                var pulse = (timeNs - reflectionTimeNs) / 5.5;
                var reflection = reflectionStrength * (1 - 2 * (pulse * pulse)) * Math.Exp(-(pulse * pulse));
                var layerPulse = (timeNs - layerTimeNs) / 8;
                var layerReflection = 0.08 * (1 - 2 * (layerPulse * layerPulse)) * Math.Exp(-(layerPulse * layerPulse));
                var noise = 0.015 * Math.Sin(timeNs * 12.9898 + trace * 78.233);

                samples[trace * SamplesPerTrace + sample] =
                    (float)(direct + reflection + layerReflection + noise);
            }
        }

        return samples;
    }

    private static float[][] Process(float[] capture, Settings settings, CancellationToken token)
    {
        var output = new float[TraceCount][];
        var dt = SampleIntervalNs * 1e-9;
        var lowRc = 1 / (2 * Math.PI * settings.LowPassMHz * 1e6);
        var lowAlpha = dt / (lowRc + dt);
        var highPassEnabled = settings.HighPassMHz > 0;
        var highAlpha = highPassEnabled
            ? 1 / (1 + dt * 2 * Math.PI * settings.HighPassMHz * 1e6)
            : 0;

        for (var trace = 0; trace < TraceCount; trace++)
        {
            token.ThrowIfCancellationRequested();
            var row = new float[SamplesPerTrace];
            var offset = trace * SamplesPerTrace;
            double previousInput = 0, highOutput = 0, lowOutput = 0;

            for (var sample = 0; sample < row.Length; sample++)
            {
                var input = capture[offset + sample];
                highOutput = highPassEnabled
                    ? highAlpha * (highOutput + input - previousInput)
                    : input;
                previousInput = input;
                lowOutput += lowAlpha * (highOutput - lowOutput);
                row[sample] = (float)(lowOutput * settings.Gain);
            }

            output[trace] = row;
        }

        return output;
    }

    private void SetStatus(string text)
    {
        _status.Text = text;
        _status.SetAppThemeColor(Label.TextColorProperty, Muted.Light, Muted.Dark);
    }

    private void ShowError(Exception exception)
    {
        if (_disposed) return;
        _status.Text = exception.Message;
        _status.SetAppThemeColor(Label.TextColorProperty, ErrorColor.Light, ErrorColor.Dark);
    }

    private async void OnUnloaded(object? sender, EventArgs args)
    {
        try { await DisposeAsync(); }
        catch (Exception exception) { Debug.WriteLine(exception); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        _overviewView.Navigated -= OnOverviewNavigated;
        _traceView.Navigated -= OnTraceNavigated;

        _lifetime.Cancel();
        await StopReplayAsync();

        if (_overviewContext is not null) await _overviewContext.DisposeAsync();
        if (_traceContext is not null) await _traceContext.DisposeAsync();
        if (_overviewTransport is not null) await _overviewTransport.DisposeAsync();
        if (_traceTransport is not null) await _traceTransport.DisposeAsync();

        _lifetime.Dispose();
    }

    private sealed record Settings(
        double RangeNs,
        double OffsetNs,
        double HighPassMHz,
        double LowPassMHz,
        double Gain,
        int TracesPerSecond);
}