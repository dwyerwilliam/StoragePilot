using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.App.Services;
using StoragePilot.Core.Model;
using StoragePilot.Core.Treemap;

namespace StoragePilot.App.ViewModels;

/// <summary>File types, largest first, with the color the treemap uses for each (§18.6, Explore).</summary>
public sealed partial class ExtensionListViewModel : ObservableObject
{
    public sealed record ExtensionRow(ushort Id, string Extension, string Description, Brush Swatch,
                                      long Bytes, double Percent, long Files);

    public ObservableCollection<ExtensionRow> Rows { get; } = new();

    [ObservableProperty] private ExtensionRow? _selectedRow;

    /// <summary>Raised when the selected row changes. Null means no row is selected.</summary>
    public event EventHandler<ExtensionRow?>? RowSelected;

    partial void OnSelectedRowChanged(ExtensionRow? value)
    {
        RowSelected?.Invoke(this, value);
    }

    public void Load(ScanResult scan, FileTypeDescriptionService descriptions)
    {
        Rows.Clear();
        List<ExtensionStat> stats = scan.ExtensionStats.OrderByDescending(s => s.Bytes).ToList();
        long total = stats.Sum(s => s.Bytes);

        for (int i = 0; i < stats.Count; i++)
        {
            ExtensionStat stat = stats[i];
            bool none = stat.Id == ExtensionTable.NoExtensionId;
            uint rgb = i < ColorPalette.FileTypes.Count ? ColorPalette.FileTypes[i] : ColorPalette.OtherFileType;

            var swatch = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            swatch.Freeze();

            Rows.Add(new ExtensionRow(
                stat.Id,
                none ? "(no extension)" : stat.Extension,
                none ? "Files without an extension" : descriptions.GetDescription(stat.Extension),
                swatch,
                stat.Bytes,
                total > 0 ? (double)stat.Bytes / total : 0,
                stat.FileCount));
        }
    }
}
