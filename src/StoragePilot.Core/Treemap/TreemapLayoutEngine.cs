using System.Buffers;
using StoragePilot.Core.Model;

namespace StoragePilot.Core.Treemap;

public sealed class TreemapLayoutEngine
{
    private const int CancellationCheckMask = 1023; // check every 1024 layout calls

    public TreemapResult Render(DirectoryNode root, ScanResult scan, int widthPx, int heightPx,
                                TreemapOptions options, ITreemapColorProvider colors, CancellationToken ct)
    {
        if (widthPx <= 0) throw new ArgumentOutOfRangeException(nameof(widthPx), "Width must be positive.");
        if (heightPx <= 0) throw new ArgumentOutOfRangeException(nameof(heightPx), "Height must be positive.");

        var state = new RenderState(widthPx, heightPx, options, colors, ct);
        Array.Fill(state.Pixels, unchecked((int)(0xFF000000u | options.BackgroundRgb)));
        var bounds = new RectD(0, 0, widthPx, heightPx);

        if (root.IsRoot && (options.ShowFreeSpace || options.ShowUnaccounted))
        {
            LayoutTopLevel(state, root, scan, bounds);
        }
        else
        {
            LayoutNode(state, NodeRef.ForDirectory(root), bounds, 0, new CushionSurface(), options.InitialHeight, -1);
        }

        return new TreemapResult
        {
            Width = widthPx,
            Height = heightPx,
            Pixels = state.Pixels,
            Cells = state.Cells,
        };
    }

    /// <summary>Lays out [root, free space?, unaccounted?] in the full bounds, then the root's subtree in its slot.</summary>
    private static void LayoutTopLevel(RenderState state, DirectoryNode root, ScanResult scan, RectD bounds)
    {
        var slots = new List<TopSlot> { new(NodeRef.ForDirectory(root), root.TotalAllocated) };
        if (state.Options.ShowFreeSpace)
        {
            slots.Add(new TopSlot(NodeRef.FreeSpace, scan.Volume.FreeBytes));
        }

        if (state.Options.ShowUnaccounted)
        {
            slots.Add(new TopSlot(NodeRef.Unaccounted, scan.UnaccountedBytes));
        }

        slots = slots.Where(s => s.Size > 0).OrderByDescending(s => s.Size).ToList();
        if (slots.Count == 0)
        {
            return;
        }

        var sizes = new double[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            sizes[i] = slots[i].Size;
        }

        var rects = new RectD[slots.Count];
        Squarifier.Layout(sizes, bounds, rects);

        for (int i = 0; i < slots.Count; i++)
        {
            NodeRef node = slots[i].Node;
            RectD rect = rects[i];
            if (node.IsDirectory)
            {
                if (rect.Area > 0)
                {
                    LayoutNode(state, node, rect, 0, new CushionSurface(), state.Options.InitialHeight, -1);
                }

                continue;
            }

            // Pseudo block: flat fill, colored here (never by the color provider).
            uint color = node.Kind == NodeKind.FreeSpace ? state.Options.FreeSpaceRgb : ColorPalette.Unaccounted;
            CushionRenderer.RenderFlat(state.Pixels, state.Width, state.Height, rect, color);
            if (rect.Area >= 1)
            {
                state.Cells.Add(new TreemapCell(rect, node, 0, -1));
            }
        }
    }

    /// <summary>Recursion is allowed here only (G-19): depth is bounded by MaxDepth and by the shrinking rectangles.</summary>
    private static void LayoutNode(RenderState state, NodeRef node, RectD rect, int depth,
                                   CushionSurface surface, double h, int parentIndex)
    {
        state.CheckCancellation();
        TreemapOptions options = state.Options;

        surface.AddRidge(rect, h); // surface is a copy (struct parameter)
        int myIndex = -1;
        if (rect.Area >= 1)
        {
            myIndex = state.Cells.Count;
            state.Cells.Add(new TreemapCell(rect, node, depth, parentIndex));
        }

        bool isLeaf = node.IsFile || rect.Width < options.MinRecurseSidePx
                      || rect.Height < options.MinRecurseSidePx || depth >= options.MaxDepth;
        if (!isLeaf)
        {
            List<LayoutItem> items = CollectItems(node.Directory!);
            if (items.Count == 0)
            {
                isLeaf = true;
            }
            else
            {
                LayoutChildren(state, items, rect, depth, surface, h, myIndex >= 0 ? myIndex : parentIndex);
            }
        }

        if (isLeaf)
        {
            CushionRenderer.RenderLeaf(state.Pixels, state.Width, state.Height, rect, surface,
                                       state.Colors.GetColor(node), options);
        }
    }

    private static List<LayoutItem> CollectItems(DirectoryNode directory)
    {
        var items = new List<LayoutItem>(directory.Children.Count + directory.Files.Length);
        foreach (DirectoryNode child in directory.Children)
        {
            if (child.TotalAllocated > 0 && (child.Flags & NodeFlags.Removed) == 0)
            {
                items.Add(new LayoutItem(NodeRef.ForDirectory(child), child.TotalAllocated));
            }
        }

        for (int i = 0; i < directory.Files.Length; i++)
        {
            long size = directory.Files[i].AttributedAllocated;
            if (size > 0)
            {
                items.Add(new LayoutItem(NodeRef.ForFile(directory, i), size));
            }
        }

        items.Sort(static (a, b) =>
        {
            int bySize = b.Size.CompareTo(a.Size);
            return bySize != 0 ? bySize : string.Compare(a.Node.GetName(), b.Node.GetName(), StringComparison.OrdinalIgnoreCase);
        });
        return items;
    }

    private static void LayoutChildren(RenderState state, List<LayoutItem> items, RectD rect, int depth,
                                       CushionSurface surface, double h, int parentIndex)
    {
        int n = items.Count;
        double[] sizes = ArrayPool<double>.Shared.Rent(n);
        RectD[] rects = ArrayPool<RectD>.Shared.Rent(n);
        try
        {
            for (int i = 0; i < n; i++)
            {
                sizes[i] = items[i].Size;
            }

            Squarifier.Layout(sizes.AsSpan(0, n), rect, rects.AsSpan(0, n));

            for (int i = 0; i < n; i++)
            {
                if (rects[i].Area > 0)
                {
                    LayoutNode(state, items[i].Node, rects[i], depth + 1, surface,
                               h * state.Options.HeightScale, parentIndex);
                }
            }
        }
        finally
        {
            ArrayPool<double>.Shared.Return(sizes);
            ArrayPool<RectD>.Shared.Return(rects);
        }
    }

    private readonly record struct LayoutItem(NodeRef Node, long Size);

    private readonly record struct TopSlot(NodeRef Node, long Size);

    /// <summary>Per-render state. Kept out of the engine so one engine instance can render concurrently.</summary>
    private sealed class RenderState
    {
        private int _calls;

        public RenderState(int width, int height, TreemapOptions options, ITreemapColorProvider colors, CancellationToken ct)
        {
            Width = width;
            Height = height;
            Options = options;
            Colors = colors;
            Ct = ct;
            Pixels = new int[width * height];
            Cells = new List<TreemapCell>(4096);
        }

        public int Width { get; }
        public int Height { get; }
        public int[] Pixels { get; }
        public List<TreemapCell> Cells { get; }
        public TreemapOptions Options { get; }
        public ITreemapColorProvider Colors { get; }
        public CancellationToken Ct { get; }

        public void CheckCancellation()
        {
            if ((++_calls & CancellationCheckMask) == 0)
            {
                Ct.ThrowIfCancellationRequested();
            }
        }
    }
}
