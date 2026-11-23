using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Logging;
using StoragePilot.Core.Model;
using StoragePilot.Core.Platform;
using StoragePilot.Core.Safety;
using StoragePilot.Core.Treemap;

namespace StoragePilot.App.ViewModels;

/// <summary>Explore page (SCR-07). Holds the tree, the file types, the treemap and the selection.</summary>
public sealed partial class ExploreViewModel : ObservableObject, INavigationAware
{
    private const int SearchDebounceMs = 300;

    private readonly AppState _state;
    private readonly SelectionService _selection;
    private readonly ShellService _shell;
    private readonly NavigationService _navigation;
    private readonly IKnownPaths _paths;
    private FindingRootIndex _badges = FindingRootIndex.Empty;
    private readonly DialogService _dialogs;
    private readonly ThemeService _theme;
    private readonly FileTypeDescriptionService _descriptions;
    private readonly ILogger _log;
    private readonly CleanupSessionFactory _sessions;
    private readonly RecycleBin _recycleBin;
    private readonly AuditLog _audit;
    private readonly SettingsService _settings;
    private ScanResult? _scan;
    private PathSafetyGuard? _manualGuard;
    private CancellationTokenSource? _searchCancellation;
    private IReadOnlyList<LegendRow> _legendRows = BuildLegend(false);

    public ExploreViewModel(AppState state, SelectionService selection, ShellService shell, DialogService dialogs,
                            ThemeService theme, FileTypeDescriptionService descriptions, NavigationService navigation,
                            IKnownPaths paths, ILogger log, CleanupSessionFactory sessions, RecycleBin recycleBin,
                            AuditLog audit, SettingsService settings)
    {
        _state = state;
        _sessions = sessions;
        _recycleBin = recycleBin;
        _audit = audit;
        _settings = settings;
        _selection = selection;
        _shell = shell;
        _navigation = navigation;
        _paths = paths;
        _dialogs = dialogs;
        _theme = theme;
        _descriptions = descriptions;
        _log = log;

        Tree = new TreeGridViewModel();
        Extensions = new ExtensionListViewModel();
        Extensions.RowSelected += (_, row) => OnExtensionRowSelected(row);

        _selection.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SelectionService.Selected))
            {
                OnSelectionChanged();
            }
        };

        _theme.ThemeChanged += (_, _) => IsDarkTheme = _theme.IsDark;
        IsDarkTheme = _theme.IsDark;
    }

    public TreeGridViewModel Tree { get; }

    public ExtensionListViewModel Extensions { get; }

    public ObservableCollection<DirectoryNode> Breadcrumbs { get; } = new();

    /// <summary>The scan the page shows. Null until a scan finishes.</summary>
    public ScanResult? Scan => _scan;

    /// <summary>The node the treemap draws. Starts at the scan root.</summary>
    [ObservableProperty] private DirectoryNode? _treemapRoot;

    [ObservableProperty] private TreemapColorMode _colorMode = TreemapColorMode.Category;

    /// <summary>Extension id to highlight in the treemap, or -1.</summary>
    [ObservableProperty] private int _highlightExtensionId = -1;

    [ObservableProperty] private bool _showFreeSpace = false;

    [ObservableProperty] private bool _showUnknownSpace = true;

    [ObservableProperty] private bool _isDarkTheme;

    [ObservableProperty] private string _searchText = string.Empty;

    [ObservableProperty] private TreeRowViewModel? _selectedRow;

    [ObservableProperty] private string _statusText = string.Empty;

    /// <summary>The shared selection. Setting it moves the tree, the treemap and the status bar.</summary>
    public NodeRef? SelectedNode
    {
        get => _selection.Selected;
        set => _selection.Selected = value;
    }

    /// <summary>Free and unknown space are drawn only for the whole drive (§18.6 Explore).</summary>
    public bool IsAtScanRoot => _scan is not null && TreemapRoot is not null && ReferenceEquals(TreemapRoot, _scan.Root);

    public bool TreemapShowFreeSpace => IsAtScanRoot && ShowFreeSpace;

    public bool TreemapShowUnknownSpace => IsAtScanRoot && ShowUnknownSpace;

    public bool CanZoomOut => TreemapRoot?.Parent is not null;

    /// <summary>Checkbox form of ColorMode: true means colors by file type.</summary>
    public bool IsFileTypeColor
    {
        get => ColorMode == TreemapColorMode.FileType;
        set => ColorMode = value ? TreemapColorMode.FileType : TreemapColorMode.Category;
    }

    /// <summary>The Legend button shows only in category mode (§18.6 Legend). In file type mode the swatches are the key.</summary>
    public bool IsLegendAvailable => !IsFileTypeColor;

    /// <summary>The treemap color legend: the 15 categories, then free space and unknown space (§18.6 Legend).</summary>
    public IReadOnlyList<LegendRow> LegendRows => _legendRows;

    /// <summary>A legend entry. ColorHex is "#RRGGBB".</summary>
    public sealed record LegendRow(string Label, string ColorHex);

    partial void OnTreemapRootChanged(DirectoryNode? value)
    {
        RebuildBreadcrumbs(value);
        OnPropertyChanged(nameof(IsAtScanRoot));
        OnPropertyChanged(nameof(TreemapShowFreeSpace));
        OnPropertyChanged(nameof(TreemapShowUnknownSpace));
        OnPropertyChanged(nameof(CanZoomOut));
    }

    partial void OnColorModeChanged(TreemapColorMode value)
    {
        OnPropertyChanged(nameof(IsFileTypeColor));
        OnPropertyChanged(nameof(IsLegendAvailable));
    }

    partial void OnIsDarkThemeChanged(bool value)
    {
        _legendRows = BuildLegend(value);
        OnPropertyChanged(nameof(LegendRows));
    }

    private static IReadOnlyList<LegendRow> BuildLegend(bool dark)
    {
        Category[] order =
        [
            Category.WindowsSystem, Category.Applications, Category.ManagedContent, Category.CachesTemp,
            Category.UpgradeLeftovers, Category.UserDocuments, Category.Media, Category.InstallersArchives,
            Category.CloudSync, Category.MailData, Category.VirtualDisks, Category.Developer,
            Category.AppData, Category.SystemFiles, Category.Other,
        ];

        var rows = new List<LegendRow>(order.Length + 2);
        foreach (Category category in order)
        {
            rows.Add(new LegendRow(ColorPalette.LegendLabel(category), $"#{ColorPalette.ForCategory(category):X6}"));
        }

        uint free = dark ? ColorPalette.FreeSpaceDark : ColorPalette.FreeSpaceLight;
        rows.Add(new LegendRow("Free space", $"#{free:X6}"));
        rows.Add(new LegendRow("Unknown space", $"#{ColorPalette.Unaccounted:X6}"));
        return rows;
    }

    partial void OnShowFreeSpaceChanged(bool value)
    {
        OnPropertyChanged(nameof(TreemapShowFreeSpace));
    }

    partial void OnShowUnknownSpaceChanged(bool value)
    {
        OnPropertyChanged(nameof(TreemapShowUnknownSpace));
    }

    partial void OnSearchTextChanged(string value)
    {
        _ = DebounceSearchAsync(value);
    }

    partial void OnSelectedRowChanged(TreeRowViewModel? value)
    {
        if (value is { Icon: not TreeRowIcon.Aggregate } row)
        {
            SelectedNode = row.Node;
        }
    }

    public Task OnNavigatedToAsync()
    {
        ScanResult? scan = _state.Scan;
        if (scan is not null && !ReferenceEquals(scan, _scan))
        {
            LoadScan(scan);
        }
        else if (_state.Findings is null && !ReferenceEquals(_badges, FindingRootIndex.Empty))
        {
            // A cleanup dropped the findings: their "Cleanable" badges no longer describe the disk.
            _badges = FindingRootIndex.Empty;
            Tree.Refresh();
        }

        // "Show in Explore" on the Plan asks for one node. Apply it after LoadScan, which resets the selection.
        if (_state.FocusNode is { } focus)
        {
            _state.FocusNode = null;
            FocusOn(focus);
        }

        IsDarkTheme = _theme.IsDark;
        return Task.CompletedTask;
    }

    /// <summary>Zooms the treemap to the folder (a file's parent folder) so its neighbours are visible, then selects
    /// the node, which reveals its tree row (§18.6).</summary>
    private void FocusOn(NodeRef node)
    {
        if (_scan is null || !node.IsDirectory && !node.IsFile)
        {
            return;
        }

        // For a directory NodeRef.Directory is the directory itself; for a file it is the parent folder.
        DirectoryNode? folder = node.Directory;
        DirectoryNode? top = folder;
        while (top?.Parent is not null)
        {
            top = top.Parent;
        }

        // Only nodes of the scan on screen. A node from an older scan would point at stale data.
        if (folder is null || !ReferenceEquals(top, _scan.Root))
        {
            return;
        }

        TreemapRoot = folder;
        SelectedNode = node;
    }

    /// <summary>Opens the Plan on the finding that covers the selected item (§18.6).</summary>
    [RelayCommand]
    private async Task WhyIsThisHereAsync()
    {
        try
        {
            FindingRootIndex.FindingRoot? root = _badges.Find(SelectedNode?.GetFullPath());
            if (root is null)
            {
                _dialogs.ShowInfo("No cleanup rule covers this item.");
                return;
            }

            _state.FocusRuleId = root.RuleId;
            await _navigation.NavigateTo<PlanViewModel>();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Could not open the Plan for the selected item");
            _dialogs.ShowError("Storage Pilot hit an unexpected problem. Details are in the log file.");
        }
    }

    /// <summary>Clicking the selected file type again clears the highlight (§18.6).</summary>
    public void ToggleExtensionHighlight(ExtensionListViewModel.ExtensionRow row)
    {
        bool clearing = HighlightExtensionId == row.Id;
        HighlightExtensionId = clearing ? -1 : row.Id;
        Extensions.SelectedRow = clearing ? null : row;
    }

    [RelayCommand]
    private void Zoom(DirectoryNode? node)
    {
        if (node is not null)
        {
            TreemapRoot = node;
        }
    }

    [RelayCommand]
    private void ZoomOut()
    {
        if (TreemapRoot?.Parent is { } parent)
        {
            ZoomAndSelect(parent);
        }
    }

    [RelayCommand]
    private void NavigateBreadcrumb(DirectoryNode? node)
    {
        if (node is not null)
        {
            ZoomAndSelect(node);
        }
    }

    /// <summary>Zoom out and breadcrumbs also select the folder, so the tree scrolls to its row and the breadcrumbs,
    /// the tree and the treemap all show the same place (§18.6).</summary>
    private void ZoomAndSelect(DirectoryNode folder)
    {
        TreemapRoot = folder;
        SelectedNode = NodeRef.ForDirectory(folder);
    }

    [RelayCommand]
    private void OpenInFileExplorer()
    {
        RunOnSelectedPath("Open in File Explorer", path => _shell.OpenFolderAndSelect(path));
    }

    [RelayCommand]
    private void CopyPath()
    {
        RunOnSelectedPath("Copy path", path => _shell.CopyPath(path));
    }

    [RelayCommand]
    private void ShowProperties()
    {
        RunOnSelectedPath("Properties", path => _shell.ShowProperties(path));
    }

    /// <summary>Enabled when the guard allows the selected item (14.6).</summary>
    private bool CanMoveToRecycleBin => ManualVerdict(out _)?.Allowed == true;

    /// <summary>Tooltip of "Move to Recycle Bin…", shown even while it is disabled, so the user sees why (18.6).</summary>
    [ObservableProperty] private string _moveToRecycleBinTip = "Select a file or folder first.";

    private void UpdateMoveToRecycleBinTip()
    {
        SafetyVerdict? verdict = ManualVerdict(out _);
        MoveToRecycleBinTip = verdict switch
        {
            null => "Select a file or folder first.",
            { Allowed: true } => "Moves this to the Recycle Bin. You can restore it from there.",
            { Reason: "Protected location" or "Protected system location" } => "Not available: Windows or an app manages this location.",
            { Reason: "Protected file" } => "Not available: Windows needs this file.",
            { Reason: "Excluded" } => "Not available: you excluded this from cleanup.",
            { Reason: "Path goes through a link" or "Links are never deleted" } => "Not available: this is a link to another folder.",
            { } denied => $"Not available: {denied.Reason}.",
        };
    }

    /// <summary>Explore's manual Move to Recycle Bin (18.6). Confirms first, shows the OneDrive warning when it applies,
    /// and writes one ManualRecycle audit record.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveToRecycleBin))]
    private void MoveToRecycleBin()
    {
        EnvironmentInfo? env = _state.Environment;
        ScanResult? scan = _scan;
        if (env is null || scan is null || SelectedNode is not { } node || node.GetFullPath() is not { } path)
        {
            return;
        }

        try
        {
            SafetyVerdict? verdict = ManualVerdict(out string? warning);
            if (verdict is not { Allowed: true } allowed)
            {
                _dialogs.ShowInfo(verdict?.Reason ?? "This item cannot be moved to the Recycle Bin.");
                return;
            }

            long bytes = SizeOf(node);
            string question = $"Move {path} ({SizeFormatter.Format(bytes)}) to the Recycle Bin?"
                              + (warning is null ? string.Empty : Environment.NewLine + Environment.NewLine + warning);
            if (!_dialogs.Confirm("Storage Pilot", question))
            {
                return;
            }

            DeleteOutcome outcome = _recycleBin.MoveToRecycleBin(path, allowed, _shell.MainWindowHandle);
            _audit.Write(new AuditRecord
            {
                TimestampUtc = DateTime.UtcNow,
                SessionId = Guid.NewGuid(),
                RecordType = "ManualRecycle",
                ProcessUser = env.ProcessUserName,
                Elevated = env.IsElevated,
                Path = path,
                Bytes = bytes,
                Outcome = outcome.Deleted ? "Succeeded" : (outcome.Reason?.ToString() ?? "Other"),
                Reason = outcome.Detail,
            });

            if (!outcome.Deleted)
            {
                _dialogs.ShowInfo(outcome.Detail ?? "Windows could not move this item to the Recycle Bin.");
                return;
            }

            scan.ApplyRemoval(node);
            Tree.Refresh();
            OnPropertyChanged(nameof(TreemapRoot));
            UpdateStatus();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Move to Recycle Bin failed for {Path}", path);
            _dialogs.ShowError("Storage Pilot hit an unexpected problem. Details are in the log file.");
        }
    }

    /// <summary>Adds the selected path to the exclusions. The next cleanup session and the next scan respect it (18.6).</summary>
    [RelayCommand]
    private void ExcludeFromCleanup()
    {
        string? path = SelectedNode?.GetFullPath();
        if (path is null)
        {
            return;
        }

        try
        {
            string normalized = PathUtil.Normalize(path);
            UserSettings current = _settings.Current;
            if (current.Exclusions.Any(existing => PathUtil.PathEquals(existing, normalized)))
            {
                _dialogs.ShowInfo("This item is already excluded from cleanup.");
                return;
            }

            _settings.Save(current with { Exclusions = [.. current.Exclusions, normalized] });
            _manualGuard = null;
            _dialogs.ShowInfo("Storage Pilot will never clean this. Plan sizes update after the next scan.");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.IO.IOException)
        {
            _log.Error(ex, "Could not exclude {Path} from cleanup", path);
            _dialogs.ShowError("Storage Pilot could not save that exclusion. Details are in the log file.");
        }
    }

    /// <summary>The guard verdict for the selected item, or null when there is no selection or environment.</summary>
    private SafetyVerdict? ManualVerdict(out string? warning)
    {
        warning = null;
        EnvironmentInfo? env = _state.Environment;
        if (env is null || SelectedNode?.GetFullPath() is not { } path)
        {
            return null;
        }

        _manualGuard ??= _sessions.CreateManualGuard(env);
        return _manualGuard.CheckManualRecycle(path, env, out warning);
    }

    private static long SizeOf(NodeRef node) => node.IsDirectory
        ? node.Directory!.TotalAllocated
        : node.IsFile ? node.GetFile().Allocated : 0;

    private void RunOnSelectedPath(string action, Action<string> work)
    {
        string? path = SelectedNode?.GetFullPath();
        if (path is null)
        {
            return;
        }

        try
        {
            work(path);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "{Action} failed for {Path}", action, path);
            _dialogs.ShowError($"{action} did not work. Details are in the log file.");
        }
    }

    private void LoadScan(ScanResult scan)
    {
        _scan = scan;
        _manualGuard = null; // a new scan gets a new guard
        _badges = FindingRootIndex.Build(_state.Findings, scan, _state.Environment, _paths, _log);
        Tree.BadgeLookup = node => _badges.BadgeFor(node.GetFullPath());
        Tree.Load(scan.Root);
        Extensions.Load(scan, _descriptions);
        HighlightExtensionId = -1;
        OnPropertyChanged(nameof(Scan));

        // Setting the root first makes the treemap and the breadcrumbs show the new scan.
        TreemapRoot = scan.Root;
        SelectedNode = NodeRef.ForDirectory(scan.Root);
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedNode));
        MoveToRecycleBinCommand.NotifyCanExecuteChanged();
        UpdateMoveToRecycleBinTip();
        TreeRowViewModel? row = SelectedNode is { } node ? Tree.RevealNode(node) : null;
        SelectedRow = row;
        UpdateStatus();
    }

    private void OnExtensionRowSelected(ExtensionListViewModel.ExtensionRow? row)
    {
        if (row is not null)
        {
            HighlightExtensionId = row.Id;
        }
    }

    private void UpdateStatus()
    {
        if (SelectedNode is not { } node)
        {
            StatusText = "Select an item in the tree or the treemap.";
            return;
        }

        long size = node.Kind switch
        {
            NodeKind.Directory => node.Directory!.TotalAllocated,
            NodeKind.File => node.GetFile().AttributedAllocated,
            _ => 0,
        };

        string path = node.GetFullPath() ?? string.Empty;
        StatusText = $"{node.GetName()}  |  {SizeFormatter.Format(size)} on disk  |  {path}";
    }

    private void RebuildBreadcrumbs(DirectoryNode? current)
    {
        Breadcrumbs.Clear();
        var chain = new List<DirectoryNode>();
        for (DirectoryNode? node = current; node is not null; node = node.Parent)
        {
            chain.Add(node);
        }

        for (int i = chain.Count - 1; i >= 0; i--)
        {
            Breadcrumbs.Add(chain[i]);
        }
    }

    private async Task DebounceSearchAsync(string text)
    {
        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;

        try
        {
            await Task.Delay(SearchDebounceMs, cancellation.Token);
            await Tree.ApplyFilterAsync(text, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _log.Debug("A newer search replaced this one");
        }
        catch (Exception ex)
        {
            _log.Error(ex, "The search failed");
            _dialogs.ShowError("The search could not finish. Details are in the log file.");
        }
    }
}
