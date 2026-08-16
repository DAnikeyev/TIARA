using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Tiara.App;

/// <summary>
/// One tile's visual: a rounded <see cref="Border"/> with a centered letter
/// <see cref="TextBlock"/>, sized to one board cell minus a gap. The stable tile id
/// is exposed as <see cref="TileId"/> and duplicated in <see cref="Tag"/> so the
/// board control can map mouse hits and engine events back to the visual.
/// </summary>
/// <remarks>
/// Positioning is transform-based (Step 07): <see cref="Canvas.Left"/>/<see cref="Canvas.Top"/>
/// stay 0 and the cell position lives in a <see cref="TranslateTransform"/> inside the
/// render transform, with a <see cref="ScaleTransform"/> sibling for the removal
/// shrink (both around the tile center via <see cref="UIElement.RenderTransformOrigin"/>).
/// The animation helpers (<see cref="MoveTo"/>, <see cref="FadeOut"/>,
/// <see cref="DropIn"/>) return <see cref="Task"/>s that complete when the animation
/// finishes, so <see cref="AnimationPlayer"/> can await whole event waves; a duration
/// of 0 snaps instantly, and <see cref="FastForward"/> completes a running animation
/// at its final value without waiting (the skip-click fast path).
/// </remarks>
public sealed class TileView : Border
{
    /// <summary>Edge length of one board cell in pixels; tiles fill it minus the gap.</summary>
    public const double CellSize = 56;

    private const double Gap = 4;

    /// <summary>Easing for swap slides (and reverts): smooth in, smooth out.</summary>
    public static readonly IEasingFunction SwapEase = new CubicEase { EasingMode = EasingMode.EaseInOut };

    /// <summary>Easing for falls and spawn drop-ins: fast start, soft landing.</summary>
    public static readonly IEasingFunction FallEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    private static readonly Brush NormalFill = Frozen(new SolidColorBrush(Color.FromRgb(0xF8, 0xF4, 0xE7)));
    private static readonly Brush NormalBorder = Frozen(new SolidColorBrush(Color.FromRgb(0x9E, 0x97, 0x86)));
    private static readonly Brush SelectedFill = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0x66)));
    private static readonly Brush SelectedBorder = Frozen(new SolidColorBrush(Color.FromRgb(0xD4, 0x8A, 0x0A)));
    private static readonly Brush LetterBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x3B, 0x3A, 0x36)));

    private readonly TranslateTransform _translate = new();
    private readonly ScaleTransform _scale = new();

    /// <summary>Animations currently running on this view; empty whenever the tile is at rest.</summary>
    private readonly List<PendingAnimation> _pending = new();

    /// <summary>Creates the tile visual; call <see cref="ApplySelected"/> to change state,
    /// <see cref="SetCell"/> to place it before it is shown.</summary>
    public TileView(int tileId, char letter)
    {
        TileId = tileId;
        Letter = letter;
        Tag = tileId;

        Width = Height = CellSize - Gap;
        CornerRadius = new CornerRadius(8);
        RenderTransformOrigin = new Point(0.5, 0.5); // shrink stays centered on the tile
        RenderTransform = new TransformGroup { Children = { _translate, _scale } };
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

    /// <summary>The letter shown; fixed per id except that a shuffle reassigns letters
    /// in place (<see cref="SetLetter"/>).</summary>
    public char Letter { get; private set; }

    /// <summary>Whether the selection highlight is on.</summary>
    public bool IsSelected { get; private set; }

    /// <summary>The cell this view occupies (or, while animating, is moving towards).</summary>
    public int Row { get; private set; }

    /// <summary>See <see cref="Row"/>.</summary>
    public int Col { get; private set; }

    /// <summary>The translate transform carrying the cell position — the source of truth for where the tile is.</summary>
    public TranslateTransform Translate => _translate;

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

    /// <summary>Replaces the shown letter — needed after a shuffle, the one engine
    /// operation that reassigns letters of existing tile ids without an event.</summary>
    public void SetLetter(char letter)
    {
        Letter = letter;
        ((TextBlock)Child).Text = letter.ToString();
    }

    /// <summary>
    /// Places the tile at (row, col) instantly — no animation. Only call while the tile
    /// is at rest (fresh views, full re-renders); <see cref="AnimationPlayer"/> animates
    /// through <see cref="MoveTo"/>/<see cref="DropIn"/> instead.
    /// </summary>
    public void SetCell(int row, int col)
    {
        Row = row;
        Col = col;
        var position = PositionOf(row, col);
        _translate.X = position.X;
        _translate.Y = position.Y;
    }

    /// <summary>
    /// Slides the tile to (row, col) over <paramref name="durationMs"/> with the given
    /// easing. Returns a task that completes when both axes finished; a duration of 0
    /// (the skip path) snaps via <see cref="SetCell"/> and completes synchronously.
    /// </summary>
    public Task MoveTo(int row, int col, int durationMs, IEasingFunction? ease = null)
    {
        if (durationMs <= 0)
        {
            SetCell(row, col);
            return Task.CompletedTask;
        }

        ease ??= SwapEase;
        var target = PositionOf(row, col);
        Row = row;
        Col = col;

        var x = Animate(_translate, TranslateTransform.XProperty, target.X, durationMs, ease);
        var y = Animate(_translate, TranslateTransform.YProperty, target.Y, durationMs, ease);
        return Task.WhenAll(x, y);
    }

    /// <summary>
    /// The removal effect: opacity and scale fall to 0 together over
    /// <paramref name="durationMs"/>, shrinking in place around the tile center. The
    /// caller removes the view from the canvas once the returned task completes.
    /// </summary>
    public Task FadeOut(int durationMs)
    {
        if (durationMs <= 0)
        {
            Opacity = 0;
            _scale.ScaleX = 0;
            _scale.ScaleY = 0;
            return Task.CompletedTask;
        }

        var fade = Animate(this, OpacityProperty, 0, durationMs, ease: null);
        var scaleX = Animate(_scale, ScaleTransform.ScaleXProperty, 0, durationMs, ease: null);
        var scaleY = Animate(_scale, ScaleTransform.ScaleYProperty, 0, durationMs, ease: null);
        return Task.WhenAll(fade, scaleX, scaleY);
    }

    /// <summary>
    /// Spawn effect: the tile starts <paramref name="spawnHeight"/> rows above its
    /// target cell (above the board, so it enters from off-screen) and falls to
    /// (row, col) with the fall easing. The default height places every tile just
    /// above the board top; <see cref="AnimationPlayer"/> passes the column's spawn
    /// count so tiles of one column keep their spacing while dropping in.
    /// </summary>
    public Task DropIn(int row, int col, int durationMs, int spawnHeight = 0)
    {
        if (spawnHeight <= 0)
            spawnHeight = row + 1; // row - (row + 1) = -1 → one row above the board

        SetCell(row - spawnHeight, col);
        if (durationMs <= 0)
        {
            SetCell(row, col);
            return Task.CompletedTask;
        }

        return MoveTo(row, col, durationMs, FallEase);
    }

    /// <summary>
    /// Completes every running animation at its final value immediately (the
    /// skip-click fast-forward): clocks are stopped, final values written as locals,
    /// awaiting tasks resolved. No-op for a tile at rest.
    /// </summary>
    public void FastForward()
    {
        while (_pending.Count > 0)
            _pending[0].Finish();
    }

    /// <summary>
    /// Animates one double property from its current value to <paramref name="to"/> and
    /// returns a task completing with the animation. The clock is detached again when it
    /// finishes (handler removed, local value written), so no animation ever outlives
    /// its tile.
    /// </summary>
    private Task Animate(IAnimatable owner, DependencyProperty property, double to, int durationMs, IEasingFunction? ease)
    {
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop, // the final value is written by the completion, not held by a live clock
        };

        var pending = new PendingAnimation(owner, property, to, animation, _pending);
        pending.Start();
        return pending.Task;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// One running per-property animation: its completion detaches the handler, stops
    /// the clock, writes the final local value and resolves the task.
    /// <see cref="Finish"/> does the same on demand — that is how
    /// <see cref="TileView.FastForward"/> turns a running animation into an instant snap.
    /// </summary>
    private sealed class PendingAnimation
    {
        private readonly IAnimatable _owner;
        private readonly DependencyProperty _property;
        private readonly double _finalValue;
        private readonly DoubleAnimation _animation;
        private readonly List<PendingAnimation> _registry;
        private readonly TaskCompletionSource<bool> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private EventHandler? _completedHandler;

        public PendingAnimation(
            IAnimatable owner,
            DependencyProperty property,
            double finalValue,
            DoubleAnimation animation,
            List<PendingAnimation> registry)
        {
            _owner = owner;
            _property = property;
            _finalValue = finalValue;
            _animation = animation;
            _registry = registry;
        }

        /// <summary>Completes when the animation reached its final value (or was fast-forwarded).</summary>
        public Task Task => _completion.Task;

        public void Start()
        {
            _completedHandler = OnCompleted;
            _animation.Completed += _completedHandler;
            _registry.Add(this);
            _owner.BeginAnimation(_property, _animation);
        }

        private void OnCompleted(object? sender, EventArgs e) => Finish();

        /// <summary>Stops the clock, fixes the final value and resolves — idempotent.</summary>
        public void Finish()
        {
            if (_completedHandler is not null)
            {
                _animation.Completed -= _completedHandler; // never leak the handler into the timeline
                _completedHandler = null;
            }

            _owner.BeginAnimation(_property, null);
            if (_owner is DependencyObject element)
                element.SetValue(_property, _finalValue);

            _registry.Remove(this);
            _completion.TrySetResult(true);
        }
    }
}
