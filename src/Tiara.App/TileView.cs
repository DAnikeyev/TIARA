using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Tiara.App;

/// <summary>
/// One tile's visual: a rounded <see cref="Border"/> with a centered letter
/// <see cref="TextBlock"/>, sized to one board cell minus a gap. The stable tile id
/// is exposed as <see cref="TileId"/> and duplicated in <see cref="Tag"/> so the
/// board control can map mouse hits and engine events back to the visual.
/// Step 07 will extend this class with transform-based animations (fall, spawn).
/// </summary>
public sealed class TileView : Border
{
    /// <summary>Edge length of one board cell in pixels; tiles fill it minus the gap.</summary>
    public const double CellSize = 56;

    private const double Gap = 4;

    private static readonly Brush NormalFill = Frozen(new SolidColorBrush(Color.FromRgb(0xF8, 0xF4, 0xE7)));
    private static readonly Brush NormalBorder = Frozen(new SolidColorBrush(Color.FromRgb(0x9E, 0x97, 0x86)));
    private static readonly Brush SelectedFill = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0x66)));
    private static readonly Brush SelectedBorder = Frozen(new SolidColorBrush(Color.FromRgb(0xD4, 0x8A, 0x0A)));
    private static readonly Brush LetterBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x3B, 0x3A, 0x36)));

    /// <summary>Creates the tile visual; call <see cref="ApplySelected"/> to change state.</summary>
    public TileView(int tileId, char letter)
    {
        TileId = tileId;
        Letter = letter;
        Tag = tileId;

        Width = Height = CellSize - Gap;
        CornerRadius = new CornerRadius(8);
        Child = new TextBlock
        {
            Text = letter.ToString(),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            Foreground = LetterBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        ApplySelected(false);
    }

    /// <summary>The stable engine tile id this visual represents (also stored in <see cref="Tag"/>).</summary>
    public int TileId { get; }

    /// <summary>The letter shown; the engine never mutates tiles, so this is fixed per id until a re-render.</summary>
    public char Letter { get; }

    /// <summary>Whether the selection highlight is on.</summary>
    public bool IsSelected { get; private set; }

    /// <summary>The top-left canvas position of the cell at (row, col), gap-centered.</summary>
    public static Point PositionOf(int row, int col) => new(col * CellSize + Gap / 2, row * CellSize + Gap / 2);

    /// <summary>Sets the selection state: golden fill + thicker amber border when selected.</summary>
    public void ApplySelected(bool selected)
    {
        IsSelected = selected;
        Background = selected ? SelectedFill : NormalFill;
        BorderBrush = selected ? SelectedBorder : NormalBorder;
        BorderThickness = new Thickness(selected ? 2.5 : 1.5);
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
