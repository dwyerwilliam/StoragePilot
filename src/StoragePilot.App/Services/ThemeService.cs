using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Serilog;

namespace StoragePilot.App.Services;

/// <summary>Applies the light, dark or high-contrast palette (§18.7).</summary>
public sealed class ThemeService
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // Key, light, dark, high contrast. Views reference these keys with DynamicResource only.
    private static readonly (string Key, string Light, string Dark, Brush HighContrast)[] Palette =
    [
        ("SP.SafeBrush", "#2E7D32", "#81C784", SystemColors.HighlightBrush),
        ("SP.ReviewBrush", "#B26A00", "#FFB74D", SystemColors.HighlightBrush),
        ("SP.AdvancedBrush", "#B3261E", "#F28B82", SystemColors.HighlightBrush),
        ("SP.InfoBrush", "#5F6368", "#BDC1C6", SystemColors.GrayTextBrush),
        ("SP.CardBrush", "#FFFFFF", "#2B2B2B", SystemColors.WindowBrush),
        ("SP.CardBorderBrush", "#E0E0E0", "#3D3D3D", SystemColors.WindowTextBrush),
        ("SP.SubtleTextBrush", "#5F6368", "#A8A8A8", SystemColors.GrayTextBrush),
        ("SP.FreeSpaceBrush", "#E6E6E6", "#3A3A3A", SystemColors.ControlBrush),

        // Shell (§18.4). Light and dark copy the Windows 11 Fluent fills. High contrast uses the selection colors.
        // SP.TextBrush: primary text for shell parts the Fluent theme does not color (MainWindow inherits black).
        ("SP.TextBrush", "#E4000000", "#FFFFFF", SystemColors.WindowTextBrush),
        ("SP.NavHoverBrush", "#08000000", "#0BFFFFFF", SystemColors.WindowBrush),
        ("SP.NavSelectedBrush", "#0F000000", "#15FFFFFF", SystemColors.HighlightBrush),
        ("SP.NavSelectedTextBrush", "#E4000000", "#FFFFFF", SystemColors.HighlightTextBrush),
        ("SP.LayerBrush", "#80FFFFFF", "#4C3A3A3A", SystemColors.WindowBrush),
        ("SP.LayerBorderBrush", "#0F000000", "#19000000", SystemColors.WindowTextBrush),
        ("SP.FocusBrush", "#E4000000", "#FFFFFF", SystemColors.WindowTextBrush),
    ];

    // The selected nav item's pill. It follows the Windows accent color, so it is set apart from the palette.
    private const string NavIndicatorKey = "SP.NavIndicatorBrush";

    private readonly ILogger _log;
    private UserSettings _settings = new();
    private bool _listening;

    public ThemeService(ILogger log)
    {
        _log = log;
    }

    /// <summary>The theme actually shown. False in high contrast.</summary>
    public bool IsDark { get; private set; }

    public event EventHandler? ThemeChanged;

    /// <summary>Applies the settings now and again whenever Windows changes its theme.</summary>
    public void Apply(UserSettings settings)
    {
        _settings = settings;
        if (!_listening)
        {
            _listening = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        ApplyCore();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        // This event can arrive on a background thread. Marshal to the UI thread (G-10).
        Application.Current?.Dispatcher.BeginInvoke(ApplyCore);
    }

    private void ApplyCore()
    {
        Application? app = Application.Current;
        if (app is null)
        {
            return;
        }

        try
        {
            if (SystemParameters.HighContrast)
            {
                // §18.7: do not set ThemeMode in high contrast (Fluent issue). Use system colors.
                IsDark = false;
                foreach (var entry in Palette)
                {
                    app.Resources[entry.Key] = entry.HighContrast;
                }

                // The pill sits on SP.NavSelectedBrush (Highlight), so it uses the text color made for Highlight.
                app.Resources[NavIndicatorKey] = SystemColors.HighlightTextBrush;
            }
            else
            {
                app.ThemeMode = _settings.Theme switch
                {
                    ThemeChoice.Light => ThemeMode.Light,
                    ThemeChoice.Dark => ThemeMode.Dark,
                    _ => ThemeMode.System,
                };

                IsDark = _settings.Theme == ThemeChoice.Dark
                         || (_settings.Theme == ThemeChoice.System && IsSystemDark());

                foreach (var entry in Palette)
                {
                    app.Resources[entry.Key] = FrozenBrush(IsDark ? entry.Dark : entry.Light);
                }

                // Fluent's accent shades: a darker one on light backgrounds, a lighter one on dark backgrounds.
                app.Resources[NavIndicatorKey] = FrozenBrush(IsDark ? SystemColors.AccentColorLight2 : SystemColors.AccentColorDark1);
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Could not apply the theme {Theme}", _settings.Theme);
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Windows dark mode: AppsUseLightTheme = 0 (§18.7). Read-only.</summary>
    private bool IsSystemDark()
    {
        try
        {
            return Registry.GetValue(PersonalizeKey, "AppsUseLightTheme", 1) is int light && light == 0;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Could not read the Windows theme setting");
            return false;
        }
    }

    private static SolidColorBrush FrozenBrush(string hex) => FrozenBrush((Color)ColorConverter.ConvertFromString(hex));

    private static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
