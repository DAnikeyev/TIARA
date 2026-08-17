using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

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
/// <remarks>
/// Step 10 adds the game feel on top: a shared frozen drop shadow, a hover hint that
/// yields to the selection state, a one-shot selection pop on a dedicated third
/// transform (<see cref="ApplySelected"/>), warm vowel ink vs dark consonant ink, a
/// font size derived from <see cref="CellSize"/>, and a two-phase letter flourish
/// (<see cref="SetLetterWithFlourish"/>) — all through the same pending-animation
/// machinery, so every effect is FastForward-safe and leaves nothing behind.
/// </remarks>
/// <remarks>
/// Step 11 adds the removal flash (<see cref="Glow"/>): the tile turns amber and
/// pulses once on its own dedicated transform, separate from the removal shrink and
/// the selection pop — one property per effect, so a glow never steals another
/// running animation's clock. The per-animation bookkeeping itself moved to the
/// shared <see cref="PendingAnimation"/> class, which the floating
/// <see cref="PopupLabel"/> overlays use as well.
/// </remarks>
/// <remarks>
/// Step 12 reuses that glow for the hint flash (<see cref="HintPulse"/>): a run of
/// glow pulses on a tile that survives — so unlike a removal glow, the resting
/// visual is restored afterwards. Each pulse is delay-bounded, so a removal
/// restarting the glow clocks mid-hint cannot strand the loop.
/// </remarks>
public sealed class TileView : Border
{
    /// <summary>Edge length of one board cell in pixels; tiles fill it minus the gap.</summary>
    public const double CellSize = 56;

    private const double Gap = 4;

    /// <summary>Letter font size as a fraction of <see cref="CellSize"/> (56 × 0.43 ≈ 24).</summary>
    private const double LetterFontScale = 0.43;

    /// <summary>Peak of the one-shot selection pop (scale 1 → 1.08 → 1 over <see cref="PopMs"/>).</summary>
    private const double PopScale = 1.08;

    /// <summary>Duration of the selection pop, in ms.</summary>
    private const int PopMs = 150;

    /// <summary>Duration of the shuffle letter flourish (fade down + fade in), in ms.</summary>
    private const int FlourishMs = 120;

    /// <summary>Duration of the removal glow flash, in ms (Step 11).</summary>
    public const int GlowMs = 140;

    /// <summary>Peak of the one-shot removal glow pulse (1 → 1.12 → 1 over <see cref="GlowMs"/>).</summary>
    private const double GlowPeak = 1.12;

    /// <summary>
    /// Grace margin over one hint pulse's duration before the fallback delay wins
    /// the <see cref="Task.WhenAny"/> race in <see cref="HintPulse"/> — enough to
    /// absorb scheduler jitter for an animation that completes on time, small enough
    /// that a stranded pulse (its clock replaced by a removal glow) unblocks the
    /// hint loop quickly.
    /// </summary>
    private const int HintPulseGraceMs = 80;

    /// <summary>Easing for swap slides (and reverts): smooth in, smooth out.</summary>
    public static readonly IEasingFunction SwapEase = new CubicEase { EasingMode = EasingMode.EaseInOut };

    /// <summary>Easing for falls and spawn drop-ins: fast start, soft landing.</summary>
    public static readonly IEasingFunction FallEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Easing of the selection pop legs: quick out, soft settle back.</summary>
    private static readonly IEasingFunction PopEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Easing of the glow pulse legs: same quick-out, soft-settle shape as the pop.</summary>
    private static readonly IEasingFunction GlowEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    private static readonly Brush NormalFill = Frozen(new SolidColorBrush(Color.FromRgb(0xF8, 0xF4, 0xE7)));
    private static readonly Brush HoverFill = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xFC, 0xF0)));
    private static readonly Brush NormalBorder = Frozen(new SolidColorBrush(Color.FromRgb(0x9E, 0x97, 0x86)));
    private static readonly Brush HoverBorder = Frozen(new SolidColorBrush(Color.FromRgb(0xC5, 0xBB, 0xA0)));
    private static readonly Brush SelectedFill = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0x66)));
    private static readonly Brush SelectedBorder = Frozen(new SolidColorBrush(Color.FromRgb(0xD4, 0x8A, 0x0A)));
    private static readonly Brush ConsonantBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x3B, 0x3A, 0x36)));
    private static readonly Brush VowelBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xB2, 0x54, 0x1E)));

    /// <summary>The removal flash (Step 11): a hot amber fill with a deeper amber rim.</summary>
    private static readonly Brush GlowFill = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xC9, 0x4D)));

    /// <summary>See <see cref="GlowFill"/>.</summary>
    private static readonly Brush GlowBorder = Frozen(new SolidColorBrush(Color.FromRgb(0xE8, 0x8A, 0x06)));

    /// <summary>
    /// One shared drop shadow for every tile (Step 10): frozen, so a single instance
    /// serves all views, and with a small blur radius so N=20 boards (400 tiles) stay cheap.
    /// </summary>
    private static readonly DropShadowEffect TileShadow = FrozenFreezable(new DropShadowEffect
    {
        BlurRadius = 5,
        ShadowDepth = 2,
        Direction = 315,
        Opacity = 0.3,
    });

    private readonly TranslateTransform _translate = new();
    private readonly ScaleTransform _scale = new();

    /// <summary>
    /// A second scale sibling dedicated to the selection pop — a separate property from
    /// the removal shrink (<see cref="_scale"/>), so a pop never replaces a running
    /// fade's animation clock and vice versa; centered scales simply compose.
    /// </summary>
    private readonly ScaleTransform _popScale = new();

    /// <summary>
    /// A third scale sibling dedicated to the removal glow (Step 11) — its own
    /// property for the same reason as <see cref="_popScale"/>: a glow never replaces
    /// a running fade's or pop's animation clock.
    /// </summary>
    private readonly ScaleTransform _glowScale = new();

    /// <summary>Animations currently running on this view; empty whenever the tile is at rest.</summary>
    private readonly List<PendingAnimation> _pending = new();

    /// <summary>The last one-shot selection pop started by <see cref="ApplySelected"/> (completed when idle).</summary>
    private Task _selectionPop = Task.CompletedTask;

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
        RenderTransform = new TransformGroup { Children = { _translate, _scale, _popScale, _glowScale } };
        Effect = TileShadow;
        Child = new TextBlock
        {
            Text = letter.ToString(),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = Math.Round(CellSize * LetterFontScale),
            FontWeight = FontWeights.Bold,
            Foreground = BrushForLetter(letter),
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

    /// <summary>Whether the mouse currently hovers the tile (visual hint only — never overrides selection).</summary>
    public bool IsHovered { get; private set; }

    /// <summary>
    /// Total glow pulses started on this view (Step 12) — read-only diagnostics so
    /// tooling can assert exactly which tiles a hint flashed; never read by the app.
    /// </summary>
    public int GlowPulses { get; private set; }

    /// <summary>True while any animation is still running on this view (assertions, fast-forward checks).</summary>
    public bool HasPendingAnimations => _pending.Count > 0;

    /// <summary>The cell this view occupies (or, while animating, is moving towards).</summary>
    public int Row { get; private set; }

    /// <summary>See <see cref="Row"/>.</summary>
    public int Col { get; private set; }

    /// <summary>
    /// Raised on every cell change (old and new cell), so <see cref="BoardControl"/>
    /// can keep its cell→view index current — <see cref="BoardControl.TileAt"/> stays
    /// O(1) instead of scanning all views (Step 21). The single funnel is
    /// <see cref="SetCellCore"/>; animations never fire it (they only animate the
    /// transform towards the already-recorded target cell).
    /// </summary>
    internal event Action<TileView, int, int, int, int>? CellChanged;

    /// <summary>The translate transform carrying the cell position — the source of truth for where the tile is.</summary>
    public TranslateTransform Translate => _translate;

    /// <summary>The last selection pop's task — completed unless a pop is currently running.</summary>
    public Task SelectionPop => _selectionPop;

    /// <summary>The top-left canvas position of the cell at (row, col), gap-centered.</summary>
    public static Point PositionOf(int row, int col) => new(col * CellSize + Gap / 2, row * CellSize + Gap / 2);

    /// <summary>Hover hint: a lighter fill/border, only ever shown on a non-selected tile.</summary>
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        IsHovered = true;
        UpdateVisual();
    }

    /// <summary>Ends the hover hint of <see cref="OnMouseEnter"/>.</summary>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        IsHovered = false;
        UpdateVisual();
    }

    /// <summary>
    /// Sets the selection state: golden fill + thicker amber border when selected — plus a
    /// one-shot scale pop (1 → 1.08 → 1, ~150 ms) on the dedicated pop transform, started
    /// fire-and-forget: it runs through the pending-animation registry, so a
    /// <see cref="FastForward"/> during the pop finishes it at scale 1 with no leaks.
    /// </summary>
    public void ApplySelected(bool selected)
    {
        IsSelected = selected;
        UpdateVisual();
        if (selected)
            _selectionPop = PlayPop(PopMs);
    }

    /// <summary>Selection beats hover beats normal — one place deciding fill, border and thickness.</summary>
    private void UpdateVisual()
    {
        if (IsSelected)
        {
            Background = SelectedFill;
            BorderBrush = SelectedBorder;
            BorderThickness = new Thickness(2.5);
        }
        else if (IsHovered)
        {
            Background = HoverFill;
            BorderBrush = HoverBorder;
            BorderThickness = new Thickness(1.5);
        }
        else
        {
            Background = NormalFill;
            BorderBrush = NormalBorder;
            BorderThickness = new Thickness(1.5);
        }
    }

    /// <summary>Replaces the shown letter — needed after a shuffle (which reassigns
    /// letters in place without an event) and, through the animation player, after a
    /// Step-18 mutation (<see cref="TileMutated"/>, which carries the letters itself).
    /// The ink follows the letter: vowels run warm, consonants stay dark.</summary>
    public void SetLetter(char letter)
    {
        Letter = letter;
        var text = (TextBlock)Child;
        text.Text = letter.ToString();
        text.Foreground = BrushForLetter(letter);
    }

    /// <summary>
    /// <see cref="SetLetter"/> with a flourish: the text fades down, the letter swaps at
    /// the bottom, and the new letter fades back in — two ~60 ms halves. Fire and forget
    /// (the shuffle path never awaits it); both halves run through the pending-animation
    /// registry, so <see cref="FastForward"/> snaps the whole flourish to its end. A
    /// duration of 0 — or an unchanged letter — falls back to the instant <see cref="SetLetter"/>.
    /// </summary>
    public async Task SetLetterWithFlourish(char letter, int durationMs = FlourishMs)
    {
        if (durationMs <= 0 || letter == Letter)
        {
            SetLetter(letter);
            return;
        }

        var text = (TextBlock)Child;
        var half = Math.Max(1, durationMs / 2);
        await Animate(text, UIElement.OpacityProperty, 0, half, ease: null);
        SetLetter(letter);
        await Animate(text, UIElement.OpacityProperty, 1, half, ease: null);
    }

    /// <summary>Vowels get the warm ink, consonants the dark one — subtle path-reading aid.</summary>
    private static Brush BrushForLetter(char letter) =>
        "AEIOU".IndexOf(char.ToUpperInvariant(letter)) >= 0 ? VowelBrush : ConsonantBrush;

    /// <summary>
    /// Places the tile at (row, col) instantly — no animation. Only call while the tile
    /// is at rest (fresh views, full re-renders); <see cref="AnimationPlayer"/> animates
    /// through <see cref="MoveTo"/>/<see cref="DropIn"/> instead.
    /// </summary>
    public void SetCell(int row, int col)
    {
        SetCellCore(row, col);
        var position = PositionOf(row, col);
        _translate.X = position.X;
        _translate.Y = position.Y;
    }

    /// <summary>
    /// The single place <see cref="Row"/>/<see cref="Col"/> change: updates the fields
    /// and raises <see cref="CellChanged"/> (unless nothing moved). The board control
    /// keeps its cell→view index current through that event.
    /// </summary>
    private void SetCellCore(int row, int col)
    {
        if (Row == row && Col == col)
            return;

        var oldRow = Row;
        var oldCol = Col;
        Row = row;
        Col = col;
        CellChanged?.Invoke(this, oldRow, oldCol, row, col);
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
        SetCellCore(row, col); // the cell is the target from now on; the transform slides towards it

        var x = Animate(_translate, TranslateTransform.XProperty, target.X, durationMs, ease);
        var y = Animate(_translate, TranslateTransform.YProperty, target.Y, durationMs, ease);
        return Task.WhenAll(x, y);
    }

    /// <summary>
    /// The removal flash (Step 11): the tile switches to the amber fill/border and
    /// pulses once on the dedicated glow transform (1 → <see cref="GlowPeak"/> → 1)
    /// over <paramref name="durationMs"/>. <see cref="AnimationPlayer"/> awaits this
    /// before the fade-out of a removal wave. Skippable like every effect: a duration
    /// of 0 only switches the fill, and a <see cref="FastForward"/> mid-pulse snaps
    /// the scale back to 1 and resolves the returned task.
    /// </summary>
    public Task Glow(int durationMs)
    {
        // The amber swap is a plain local write; the awaitable, skippable part is the pulse.
        Background = GlowFill;
        BorderBrush = GlowBorder;
        BorderThickness = new Thickness(2.5);
        GlowPulses++;

        if (durationMs <= 0)
            return Task.CompletedTask;

        var x = new PendingAnimation(_glowScale, ScaleTransform.ScaleXProperty, 1.0, MakeGlowAnimation(durationMs), _pending);
        var y = new PendingAnimation(_glowScale, ScaleTransform.ScaleYProperty, 1.0, MakeGlowAnimation(durationMs), _pending);
        x.Start();
        y.Start();
        return Task.WhenAll(x.Task, y.Task);
    }

    private static DoubleAnimationUsingKeyFrames MakeGlowAnimation(int durationMs)
    {
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            FillBehavior = FillBehavior.Stop, // as everywhere: the final value is written by the completion
        };

        animation.KeyFrames.Add(new EasingDoubleKeyFrame(
            GlowPeak, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs * 0.35)), GlowEase));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(
            1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs)), GlowEase));
        return animation;
    }

    /// <summary>
    /// The hint flash (Step 12): <paramref name="pulses"/> glow pulses back to back,
    /// then the resting visual is restored — unlike a removal glow the tile survives
    /// the flash, so its selection/hover/normal look must come back. Each pulse is
    /// bounded by a small delay fallback (<see cref="HintPulseGraceMs"/> beyond its
    /// duration): if a removal restarts the glow clocks mid-hint, the abandoned
    /// pulse's task would never complete, and the fallback keeps this loop going
    /// instead of stranding it (the board control retires the run between pulses).
    /// </summary>
    public async Task HintPulse(int pulses, int durationMs)
    {
        for (var i = 0; i < pulses; i++)
            await Task.WhenAny(Glow(durationMs), Task.Delay(durationMs + HintPulseGraceMs));

        UpdateVisual();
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
    /// The one-shot selection pop: both axes of the pop transform run the same keyframe
    /// timeline (1 → <see cref="PopScale"/> at 40% → 1), so a single
    /// <see cref="FastForward"/> finishes the whole effect at once — one pending entry
    /// per axis, no chained phases that could outlive the fast-forward.
    /// </summary>
    private Task PlayPop(int durationMs)
    {
        var x = new PendingAnimation(_popScale, ScaleTransform.ScaleXProperty, 1.0, MakePopAnimation(durationMs), _pending);
        var y = new PendingAnimation(_popScale, ScaleTransform.ScaleYProperty, 1.0, MakePopAnimation(durationMs), _pending);
        x.Start();
        y.Start();
        return Task.WhenAll(x.Task, y.Task);
    }

    private static DoubleAnimationUsingKeyFrames MakePopAnimation(int durationMs)
    {
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            FillBehavior = FillBehavior.Stop, // as everywhere: the final value is written by the completion
        };

        animation.KeyFrames.Add(new EasingDoubleKeyFrame(
            PopScale, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs * 0.4)), PopEase));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(
            1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs)), PopEase));
        return animation;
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

    private static T FrozenFreezable<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
