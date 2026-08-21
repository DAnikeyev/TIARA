namespace Tiara.Mobile.Game;

/// <summary>
/// One tile's visual (Step 20): a rounded <see cref="Border"/> with a centered letter
/// <see cref="Label"/>, sized to one board cell minus a gap — the MAUI twin of the
/// WPF project's TileView. Position is translation-based inside the board's
/// <see cref="AbsoluteLayout"/> (layout bounds stay at the origin), so
/// <c>TranslateTo</c> moves the tile exactly like the WPF TranslateTransform.
/// </summary>
/// <remarks>
/// Every animation helper returns a <see cref="Task"/> completing when the effect
/// finishes (MAUI's <c>ViewExtensions</c>), so the mobile animation player can await
/// whole event waves; a duration of 0 snaps instantly, and
/// <see cref="FastForward"/> completes a running animation at its final value
/// without waiting — the skip-tap fast path. Final targets are tracked per property
/// (<see cref="_targetX"/> etc.) so a fast-forward can snap mid-flight, mirroring
/// the WPF PendingAnimation registry with three fields.
/// </remarks>
public sealed class TileVisual : Border
{
    /// <summary>Edge length of one board cell in dip; tiles fill it minus the gap.</summary>
    public const double CellSize = 48;

    private const double Gap = 4;

    /// <summary>Letter font size as a fraction of <see cref="CellSize"/> (48 × 0.42 ≈ 20).</summary>
    private const double LetterFontScale = 0.42;

    /// <summary>Peak of the one-shot selection pop and the removal/hint glow pulse.</summary>
    private const double PulseScale = 1.08;

    /// <summary>Duration of the shuffle letter flourish halves is derived from the caller's duration.</summary>
    private const double GlowPeak = 1.12;

    private static readonly Color NormalFill = Color.FromArgb("#F8F4E7");
    private static readonly Color NormalStroke = Color.FromArgb("#FF9E9786");
    private static readonly Color SelectedFill = Color.FromArgb("#FFD966");
    private static readonly Color SelectedStroke = Color.FromArgb("#D48A0A");
    private static readonly Color GlowFill = Color.FromArgb("#FFC94D");
    private static readonly Color GlowStroke = Color.FromArgb("#E88A06");
    private static readonly Color RejectFill = Color.FromArgb("#F85149");
    private static readonly Color RejectStroke = Color.FromArgb("#B03530");
    private static readonly Color ConsonantInk = Color.FromArgb("#3B3A36");
    private static readonly Color VowelInk = Color.FromArgb("#B2541E");

    private readonly LetterLabel _letter;

    // Fast-forward targets: what each animated property is moving towards (or rests at).
    private double _targetX;
    private double _targetY;
    private double _targetScale = 1;
    private double _targetOpacity = 1;
    private char? _targetLetter;

    public TileVisual(int tileId, char letter)
    {
        TileId = tileId;
        _letter = new LetterLabel(letter);

        WidthRequest = HeightRequest = CellSize - Gap;
        StrokeShape = Rounded(8);
        Padding = 0;
        Content = _letter;
        InputTransparent = true; // trail input is board-level (PointerGestureRecognizer)

        ApplySelected(false);
    }

    private static Microsoft.Maui.Controls.Shapes.RoundRectangle Rounded(double radius) => new()
    {
        CornerRadius = (float)radius,
    };

    private sealed class LetterLabel(char letter) : Label
    {
        public char Current { get; private set; } = letter;

        public void Set(char value)
        {
            Current = value;
            Text = value.ToString();
            TextColor = InkFor(value);
        }
    }

    /// <summary>The stable engine tile id this visual represents.</summary>
    public int TileId { get; }

    /// <summary>The letter shown; fixed per id except that a shuffle or mutation re-letters in place.</summary>
    public char Letter => _letter.Current;

    /// <summary>Whether the selection highlight is on.</summary>
    public bool IsSelected { get; private set; }

    /// <summary>The cell this view occupies (or, while animating, is moving towards).</summary>
    public int Row { get; private set; }

    /// <summary>See <see cref="Row"/>.</summary>
    public int Col { get; private set; }

    /// <summary>The top-left position of the cell at (row, col), gap-centered.</summary>
    public static (double X, double Y) PositionOf(int row, int col) =>
        (col * CellSize + Gap / 2, row * CellSize + Gap / 2);

    private static Color InkFor(char letter) =>
        "AEIOU".IndexOf(char.ToUpperInvariant(letter)) >= 0 ? VowelInk : ConsonantInk;

    /// <summary>Sets the selection state: golden fill + thicker amber border when selected, plus a
    /// one-shot scale pop. The pop is fire-and-forget — a FastForward snaps it to scale 1.</summary>
    public void ApplySelected(bool selected)
    {
        IsSelected = selected;
        UpdateVisual();
        if (selected)
            _ = PopAsync(150);
    }

    private void UpdateVisual()
    {
        if (IsSelected)
        {
            Background = SelectedFill;
            Stroke = SelectedStroke;
            StrokeThickness = 2.5;
        }
        else
        {
            Background = NormalFill;
            Stroke = NormalStroke;
            StrokeThickness = 1.5;
        }
    }

    /// <summary>Replaces the shown letter; the ink follows the letter (vowels warm, consonants dark).</summary>
    public void SetLetter(char letter)
    {
        _targetLetter = letter;
        _letter.Set(letter);
    }

    /// <summary>
    /// <see cref="SetLetter"/> with a flourish: the text fades down, the letter swaps at
    /// the bottom, and the new letter fades back in. A duration of 0 — or an unchanged
    /// letter — falls back to the instant <see cref="SetLetter"/> (the skip path).
    /// </summary>
    public async Task SetLetterWithFlourish(char letter, int durationMs = 120)
    {
        if (durationMs <= 0 || letter == Letter)
        {
            SetLetter(letter);
            return;
        }

        // Register the target up front: a FastForward mid-flourish (before the swap at
        // the bottom of the fade) must still land on the NEW letter, not the old one.
        _targetLetter = letter;
        var half = Math.Max(1, durationMs / 2);
        await _letter.FadeTo(0, (uint)half);
        SetLetter(letter);
        await _letter.FadeTo(1, (uint)half);
    }

    /// <summary>Places the tile at (row, col) instantly — fresh views, full re-renders and skips.</summary>
    public void SetCell(int row, int col)
    {
        Row = row;
        Col = col;
        (TranslationX, TranslationY) = PositionOf(row, col);
        (_targetX, _targetY) = (TranslationX, TranslationY);
    }

    /// <summary>
    /// Slides the tile to (row, col) over <paramref name="durationMs"/> with the given
    /// easing. A duration of 0 snaps via <see cref="SetCell"/> and completes synchronously.
    /// </summary>
    public async Task MoveTo(int row, int col, int durationMs, Easing? ease = null)
    {
        ease ??= Easing.CubicInOut;
        Row = row;
        Col = col;
        (_targetX, _targetY) = PositionOf(row, col);

        if (durationMs <= 0)
        {
            SetCell(row, col);
            return;
        }

        await this.TranslateTo(_targetX, _targetY, (uint)durationMs, ease);
    }

    /// <summary>
    /// The removal flash: the tile switches to the amber fill/border and pulses once
    /// (1 → <see cref="GlowPeak"/> → 1). A duration of 0 only switches the fill.
    /// </summary>
    public async Task Glow(int durationMs)
    {
        Background = GlowFill;
        Stroke = GlowStroke;
        StrokeThickness = 2.5;

        if (durationMs <= 0)
            return;

        var up = Math.Max(1, durationMs * 35 / 100);
        await this.ScaleTo(GlowPeak, (uint)up, Easing.CubicOut);
        await this.ScaleTo(_targetScale = 1, (uint)Math.Max(1, durationMs - up), Easing.CubicOut);
    }

    /// <summary>
    /// A glow pulse run that restores the resting visual afterwards (the tile survives,
    /// unlike a removal). Used for hints and the mutation flash.
    /// </summary>
    public async Task HintPulse(int pulses, int durationMs)
    {
        for (var i = 0; i < pulses; i++)
            await Glow(durationMs);

        UpdateVisual();
    }

    /// <summary>
    /// The rejection flash: one red pulse (an invalid trail's tiles), then the resting
    /// look returns — the mobile twin of the WPF rejection flash.
    /// </summary>
    public async Task RejectPulse(int durationMs)
    {
        Background = RejectFill;
        Stroke = RejectStroke;
        StrokeThickness = 2.5;
        if (durationMs <= 0)
        {
            UpdateVisual();
            return;
        }

        await Task.WhenAll(
            this.ScaleTo(GlowPeak, (uint)Math.Max(1, durationMs / 2), Easing.CubicOut),
            this.FadeTo(0.6, (uint)Math.Max(1, durationMs / 2)));
        await Task.WhenAll(
            this.ScaleTo(_targetScale = 1, (uint)Math.Max(1, durationMs / 2), Easing.CubicOut),
            this.FadeTo(_targetOpacity = 1, (uint)Math.Max(1, durationMs / 2)));
        UpdateVisual();
    }

    /// <summary>The removal effect: opacity and scale fall to 0 together, shrinking in place.</summary>
    public async Task FadeOut(int durationMs)
    {
        _targetOpacity = 0;
        _targetScale = 0;

        if (durationMs <= 0)
        {
            Opacity = 0;
            Scale = 0;
            return;
        }

        await Task.WhenAll(
            this.FadeTo(0, (uint)durationMs),
            this.ScaleTo(0, (uint)durationMs));
    }

    /// <summary>
    /// Spawn effect: the tile starts <paramref name="spawnHeight"/> rows above its target
    /// cell (above the board, so it enters from off-screen) and falls to (row, col).
    /// </summary>
    public async Task DropIn(int row, int col, int durationMs, int spawnHeight)
    {
        if (spawnHeight <= 0)
            spawnHeight = row + 1; // one row above the board

        SetCell(row - spawnHeight, col);
        if (durationMs <= 0)
        {
            SetCell(row, col);
            return;
        }

        await MoveTo(row, col, durationMs, Easing.CubicOut);
    }

    /// <summary>The one-shot selection pop: 1 → <see cref="PulseScale"/> → back to 1.</summary>
    private async Task PopAsync(int durationMs)
    {
        var up = Math.Max(1, durationMs * 40 / 100);
        await this.ScaleTo(PulseScale, (uint)up, Easing.CubicOut);
        await this.ScaleTo(_targetScale = 1, (uint)Math.Max(1, durationMs - up), Easing.CubicOut);
    }

    /// <summary>
    /// Completes every running animation at its final value immediately (the skip-tap
    /// fast-forward): animations are aborted, tracked targets written as locals, a
    /// half-swapped letter flourish snapped to its end.
    /// </summary>
    public void FastForward()
    {
        this.CancelAnimations();
        _letter.CancelAnimations();

        TranslationX = _targetX;
        TranslationY = _targetY;
        Scale = _targetScale;
        Opacity = _targetOpacity;
        if (_targetLetter is { } letter)
            SetLetter(letter);
        _letter.Opacity = 1;
    }
}
