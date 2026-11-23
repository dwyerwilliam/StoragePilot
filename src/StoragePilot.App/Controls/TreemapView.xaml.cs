using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Serilog;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Model;
using StoragePilot.Core.Treemap;

namespace StoragePilot.App.Controls;

/// <summary>
/// Squarified treemap with cushion shading (§17.7). Layout and pixels are computed off the UI thread;
/// the WriteableBitmap is created and written on the UI thread only (G-10).
/// </summary>
public partial class TreemapView : UserControl
{
    private const int HoverDelayMs = 400;
    private static readonly TimeSpan RenderDelay = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan MoveThrottle = TimeSpan.FromMilliseconds(33); // about 30 Hz

    public static readonly DependencyProperty RootProperty =
        DependencyProperty.Register(nameof(Root), typeof(DirectoryNode), typeof(TreemapView),
            new FrameworkPropertyMetadata(null, OnRenderPropertyChanged));

    public static readonly DependencyProperty ScanProperty =
        DependencyProperty.Register(nameof(Scan), typeof(ScanResult), typeof(TreemapView),
            new FrameworkPropertyMetadata(null, OnRenderPropertyChanged));

    public static readonly DependencyProperty SelectedNodeProperty =
        DependencyProperty.Register(nameof(SelectedNode), typeof(NodeRef?), typeof(TreemapView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedNodeChanged));

    public static readonly DependencyProperty ColorModeProperty =
        DependencyProperty.Register(nameof(ColorMode), typeof(TreemapColorMode), typeof(TreemapView),
            new FrameworkPropertyMetadata(TreemapColorMode.Category, OnRenderPropertyChanged));

    public static readonly DependencyProperty HighlightExtensionIdProperty =
        DependencyProperty.Register(nameof(HighlightExtensionId), typeof(int), typeof(TreemapView),
            new FrameworkPropertyMetadata(-1, OnRenderPropertyChanged));

    public static readonly DependencyProperty ShowFreeSpaceProperty =
        DependencyProperty.Register(nameof(ShowFreeSpace), typeof(bool), typeof(TreemapView),
            new FrameworkPropertyMetadata(false, OnRenderPropertyChanged));

    public static readonly DependencyProperty ShowUnaccountedProperty =
        DependencyProperty.Register(nameof(ShowUnaccounted), typeof(bool), typeof(TreemapView),
            new FrameworkPropertyMetadata(false, OnRenderPropertyChanged));

    public static readonly DependencyProperty IsDarkThemeProperty =
        DependencyProperty.Register(nameof(IsDarkTheme), typeof(bool), typeof(TreemapView),
            new FrameworkPropertyMetadata(false, OnRenderPropertyChanged));

    public static readonly DependencyProperty ZoomCommandProperty =
        DependencyProperty.Register(nameof(ZoomCommand), typeof(ICommand), typeof(TreemapView), new PropertyMetadata(null));

    private readonly TreemapLayoutEngine _engine = new();
    private readonly DispatcherTimer _renderTimer;
    private CancellationTokenSource? _renderCts;
    private WriteableBitmap? _bitmap;
    private TreemapResult? _result;
    private DateTime _lastMoveUtc = DateTime.MinValue;
    private int _hoverIndex = -1;

    public TreemapView()
    {
        InitializeComponent();

        _renderTimer = new DispatcherTimer { Interval = RenderDelay };
        _renderTimer.Tick += OnRenderTimerTick;

        SizeChanged += (_, _) => RequestRender();
        RootGrid.MouseMove += OnMouseMove;
        RootGrid.MouseLeave += (_, _) => ClearHover();
        RootGrid.MouseLeftButtonDown += OnMouseLeftButtonDown;
        ToolTipService.SetInitialShowDelay(RootGrid, HoverDelayMs);
        ToolTipService.SetShowDuration(RootGrid, 30000);
    }

    public DirectoryNode? Root
    {
        get => (DirectoryNode?)GetValue(RootProperty);
        set => SetValue(RootProperty, value);
    }

    public ScanResult? Scan
    {
        get => (ScanResult?)GetValue(ScanProperty);
        set => SetValue(ScanProperty, value);
    }

    /// <summary>Two-way by default. The generated setter of SelectionService already ignores equal values.</summary>
    public NodeRef? SelectedNode
    {
        get => (NodeRef?)GetValue(SelectedNodeProperty);
        set => SetValue(SelectedNodeProperty, value);
    }

    public TreemapColorMode ColorMode
    {
        get => (TreemapColorMode)GetValue(ColorModeProperty);
        set => SetValue(ColorModeProperty, value);
    }

    /// <summary>File-type extension id to highlight, or -1 for none.</summary>
    public int HighlightExtensionId
    {
        get => (int)GetValue(HighlightExtensionIdProperty);
        set => SetValue(HighlightExtensionIdProperty, value);
    }

    public bool ShowFreeSpace
    {
        get => (bool)GetValue(ShowFreeSpaceProperty);
        set => SetValue(ShowFreeSpaceProperty, value);
    }

    public bool ShowUnaccounted
    {
        get => (bool)GetValue(ShowUnaccountedProperty);
        set => SetValue(ShowUnaccountedProperty, value);
    }

    public bool IsDarkTheme
    {
        get => (bool)GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    /// <summary>Invoked with a DirectoryNode on double-click.</summary>
    public ICommand? ZoomCommand
    {
        get => (ICommand?)GetValue(ZoomCommandProperty);
        set => SetValue(ZoomCommandProperty, value);
    }

    private static void OnRenderPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((TreemapView)d).RequestRender();
    }

    private static void OnSelectedNodeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((TreemapView)d).UpdateSelectionOverlay();
    }

    /// <summary>Debounce: restarts a 150 ms timer on every change (§17.7 step 1).</summary>
    private void RequestRender()
    {
        _renderTimer.Stop();
        _renderTimer.Start();
    }

    private async void OnRenderTimerTick(object? sender, EventArgs e)
    {
        _renderTimer.Stop();
        try
        {
            await RenderAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The treemap could not be drawn");
        }
    }

    private async Task RenderAsync()
    {
        // §17.7 step 2: cancel the previous render, then measure on the UI thread.
        _renderCts?.Cancel();
        _renderCts?.Dispose();
        var cts = new CancellationTokenSource();
        _renderCts = cts;
        CancellationToken token = cts.Token;

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        int width = (int)Math.Round(ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Round(ActualHeight * dpi.DpiScaleY);
        if (width < 4 || height < 4)
        {
            return;
        }

        // §17.7 step 3: capture every input into locals. Never read dependency properties off the UI thread.
        DirectoryNode? root = Root;
        ScanResult? scan = Scan;
        if (root is null || scan is null)
        {
            ClearImage();
            return;
        }

        TreemapColorMode colorMode = ColorMode;
        int highlight = HighlightExtensionId;
        bool dark = IsDarkTheme;
        var options = new TreemapOptions
        {
            ShowFreeSpace = ShowFreeSpace,
            ShowUnaccounted = ShowUnaccounted,
            FreeSpaceRgb = dark ? ColorPalette.FreeSpaceDark : ColorPalette.FreeSpaceLight,
        };

        ITreemapColorProvider baseColors = colorMode == TreemapColorMode.FileType
            ? new ExtensionColorProvider(scan.ExtensionStats)
            : new CategoryColorProvider();
        ITreemapColorProvider colors = highlight >= 0
            ? new HighlightColorProvider(baseColors, (ushort)highlight)
            : baseColors;

        var timer = Stopwatch.StartNew();
        TreemapResult result;
        try
        {
            result = await Task.Run(() => _engine.Render(root, scan, width, height, options, colors, token), token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // §17.7 step 4: back on the UI thread. Create or reuse the bitmap and write the pixels.
        if (token.IsCancellationRequested)
        {
            return;
        }

        if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
        {
            _bitmap = new WriteableBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Bgr32, null);
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, width, height), result.Pixels, width * 4, 0);
        TreemapImage.Source = _bitmap;
        _result = result;
        UpdateSelectionOverlay();
        Log.Information("Treemap drawn in {Ms} ms at {Width}x{Height}", timer.ElapsedMilliseconds, width, height);
    }

    private void ClearImage()
    {
        TreemapImage.Source = null;
        _result = null;
        _bitmap = null;
        HideOverlay();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        // Throttled to about 30 Hz.
        DateTime now = DateTime.UtcNow;
        if (now - _lastMoveUtc < MoveThrottle)
        {
            return;
        }

        _lastMoveUtc = now;
        if (_result is null)
        {
            return;
        }

        int index = HitTestAt(e);
        if (index == _hoverIndex)
        {
            return;
        }

        _hoverIndex = index;
        RootGrid.ToolTip = index >= 0 ? DescribeCell(_result.Cells[index]) : null;
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_result is null)
        {
            return;
        }

        int index = HitTestAt(e);
        if (index < 0)
        {
            return;
        }

        NodeRef node = _result.Cells[index].Node;
        Focus();
        SelectedNode = node;

        if (e.ClickCount == 2 && node.IsDirectory)
        {
            ICommand? zoom = ZoomCommand;
            if (zoom is not null && zoom.CanExecute(node.Directory))
            {
                zoom.Execute(node.Directory);
            }
        }
    }

    private int HitTestAt(MouseEventArgs e)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        Point p = e.GetPosition(TreemapImage);
        return _result!.HitTest(p.X * dpi.DpiScaleX, p.Y * dpi.DpiScaleY);
    }

    private void ClearHover()
    {
        _hoverIndex = -1;
        RootGrid.ToolTip = null;
    }

    private static string DescribeCell(TreemapCell cell)
    {
        NodeRef node = cell.Node;
        string name = node.GetName();
        if (node.Kind is NodeKind.FreeSpace or NodeKind.Unaccounted)
        {
            return name;
        }

        long size;
        Category category;
        if (node.IsDirectory)
        {
            size = node.Directory!.TotalAllocated;
            category = node.Directory.Category;
        }
        else
        {
            FileRecord file = node.GetFile();
            size = file.AttributedAllocated;
            category = file.Category;
        }

        return string.Join(Environment.NewLine,
            name,
            SizeFormatter.Format(size) + " on disk",
            node.GetFullPath() ?? name,
            ColorPalette.LegendLabel(category));
    }

    /// <summary>Moves the selection rectangles only. The bitmap is not re-rendered (§17.7).</summary>
    private void UpdateSelectionOverlay()
    {
        if (_result is null || SelectedNode is not { } selected)
        {
            HideOverlay();
            return;
        }

        int index = _result.FindCell(selected);
        NodeRef? walk = selected;
        while (index < 0 && walk is { } current)
        {
            walk = ParentOf(current);
            if (walk is { } parent)
            {
                index = _result.FindCell(parent);
            }
        }

        if (index < 0)
        {
            HideOverlay();
            return;
        }

        RectD rect = _result.Cells[index].Rect;
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double x = rect.X / dpi.DpiScaleX;
        double y = rect.Y / dpi.DpiScaleY;
        double w = rect.Width / dpi.DpiScaleX;
        double h = rect.Height / dpi.DpiScaleY;

        Canvas.SetLeft(SelectionOuter, x);
        Canvas.SetTop(SelectionOuter, y);
        SelectionOuter.Width = w;
        SelectionOuter.Height = h;
        SelectionOuter.Visibility = Visibility.Visible;

        Canvas.SetLeft(SelectionInner, x + 1);
        Canvas.SetTop(SelectionInner, y + 1);
        SelectionInner.Width = Math.Max(0, w - 2);
        SelectionInner.Height = Math.Max(0, h - 2);
        SelectionInner.Visibility = Visibility.Visible;
    }

    private void HideOverlay()
    {
        SelectionOuter.Visibility = Visibility.Collapsed;
        SelectionInner.Visibility = Visibility.Collapsed;
    }

    /// <summary>The node that contains this one: a file's folder, or a folder's parent.</summary>
    private static NodeRef? ParentOf(NodeRef node)
    {
        if (node.IsFile)
        {
            return NodeRef.ForDirectory(node.Directory!);
        }

        if (node.IsDirectory && node.Directory!.Parent is { } parent)
        {
            return NodeRef.ForDirectory(parent);
        }

        return null;
    }
}
