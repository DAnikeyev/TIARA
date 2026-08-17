using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Tiara.App;

/// <summary>
/// Step 11's floating feedback overlay: a pill-shaped <see cref="Border"/> with rich
/// text, layered over the board by <see cref="BoardControl"/> — a word popup
/// (<c>LASER +10</c>) rises and fades at the cleared word's centroid, the combo
/// banner (<c>COMBO ×2</c>) flashes in the board center. Pure visuals:
/// <see cref="UIElement.IsHitTestVisible"/> is off, so a popup never blocks input.
/// </summary>
/// <remarks>
/// Step 14 adds the two long-lived <see cref="BoardControl"/> banners built from
/// the same machinery: <see cref="NewBest"/> (the golden score-record flash) and
/// <see cref="RoundOver"/> (the dead-board round summary) — both fade in place and
/// retire themselves, exactly like the transient popups; only the board's sweep
/// policies differ (see <see cref="BoardControl"/>).
/// </remarks>
/// <remarks>
/// Motion runs through the same pending-animation machinery as <see cref="TileView"/>
/// (the shared <see cref="PendingAnimation"/>): <see cref="PlayAsync"/> animates
/// <see cref="Canvas.Top"/> (the rise) and <see cref="UIElement.Opacity"/> (the fade)
/// and completes when both finished; <see cref="FastForward"/> snaps both to their
/// final values, which is how a skip or the board's popup sweep removes a live popup
/// without leaking a clock or a handler. Durations/offsets live on
/// <see cref="BoardControl"/> — the label only plays what it is given.
/// </remarks>
public sealed class PopupLabel : Border
{
    /// <summary>Rise easing: quick lift, soft drift at the top.</summary>
    private static readonly IEasingFunction RiseEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Fade easing: ease-in, so the text stays readable for most of its life.</summary>
    private static readonly IEasingFunction FadeEase = new CubicEase { EasingMode = EasingMode.EaseIn };

    private static readonly Brush WordFill = Frozen(new SolidColorBrush(Color.FromArgb(0xE5, 0x1F, 0x26, 0x30)));
    private static readonly Brush WordRim = Frozen(new SolidColorBrush(Color.FromArgb(0x99, 0xD4, 0x89, 0x0A)));
    private static readonly Brush WordInk = Frozen(new SolidColorBrush(Color.FromRgb(0xE6, 0xED, 0xF3)));
    private static readonly Brush ScoreInk = Frozen(new SolidColorBrush(Color.FromRgb(0x7E, 0xE7, 0x87)));
    private static readonly Brush ComboFill = Frozen(new SolidColorBrush(Color.FromArgb(0xCC, 0x16, 0x1B, 0x22)));
    private static readonly Brush ComboRim = Frozen(new SolidColorBrush(Color.FromRgb(0x8A, 0x6D, 0x1A)));
    private static readonly Brush ComboInk = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0x66)));
    private static readonly Brush OverFill = Frozen(new SolidColorBrush(Color.FromArgb(0xE5, 0x1B, 0x1F, 0x27)));
    private static readonly Brush OverRim = Frozen(new SolidColorBrush(Color.FromRgb(0xB6, 0x42, 0x3C)));
    private static readonly Brush OverHeadlineInk = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0xAD)));
    private static readonly Brush OverSummaryInk = Frozen(new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xD9)));

    /// <summary>Animations currently running on this popup; empty whenever it is at rest.</summary>
    private readonly List<PendingAnimation> _pending = new();

    private PopupLabel(params Inline[] inlines)
    {
        // Overlays never take input: clicks fall through to the board beneath them.
        IsHitTestVisible = false;
        var text = new TextBlock
        {
            TextAlignment = TextAlignment.Center,
            FontFamily = new FontFamily("Segoe UI"),
        };
        foreach (var inline in inlines)
            text.Inlines.Add(inline);
        Child = text;

        // LineBreak contributes no text, so multi-line banners still read as one string.
        Text = string.Concat(inlines.Select(i => i is Run run ? run.Text : string.Empty));
    }

    /// <summary>The popup's plain text (e.g. <c>LASER +10</c>, <c>COMBO ×2</c>) — for assertions.</summary>
    public string Text { get; }

    /// <summary>
    /// A word popup: the word upper-case plus its score contribution — points =
    /// length × (wave+1), exactly how the engine scores a wave
    /// (Σ word lengths × (1 + wave index)).
    /// </summary>
    public static PopupLabel WordScore(string word, int wave)
    {
        var points = word.Length * (wave + 1);
        return new PopupLabel(
            new Run(word.ToUpperInvariant()) { Foreground = WordInk },
            new Run($" +{points}") { Foreground = ScoreInk })
        {
            Background = WordFill,
            BorderBrush = WordRim,
            BorderThickness = new Thickness(1.25),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 3, 9, 4),
        }.Styled(FontWeights.Bold, 14);
    }

    /// <summary>The combo banner: <c>COMBO ×N</c> with N = wave+1, bigger and golden.</summary>
    public static PopupLabel Combo(int wave)
    {
        return new PopupLabel(new Run($"COMBO ×{wave + 1}") { Foreground = ComboInk })
        {
            Background = ComboFill,
            BorderBrush = ComboRim,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 6, 16, 8),
        }.Styled(FontWeights.Bold, 22);
    }

    /// <summary>
    /// The Step 14 score-record flash: <c>NEW BEST!</c> in the combo banner's golden
    /// voice — one per record-breaking finished move, spawned by
    /// <see cref="BoardControl.ShowNewBestBanner"/>.
    /// </summary>
    public static PopupLabel NewBest()
    {
        return new PopupLabel(new Run("NEW BEST!") { Foreground = ComboInk })
        {
            Background = ComboFill,
            BorderBrush = ComboRim,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(18, 7, 18, 9),
        }.Styled(FontWeights.Bold, 20);
    }

    /// <summary>
    /// The Step 14 dead-board round summary: an alert-voiced two-line banner — the
    /// headline ("No moves left — round over.") over the round's closing numbers —
    /// spawned by <see cref="BoardControl.ShowRoundOverBanner(string, string)"/>.
    /// </summary>
    public static PopupLabel RoundOver(string headline, string summary)
    {
        return new PopupLabel(
            new Run(headline) { Foreground = OverHeadlineInk },
            new LineBreak(),
            new Run(summary) { Foreground = OverSummaryInk })
        {
            Background = OverFill,
            BorderBrush = OverRim,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 8, 16, 10),
        }.Styled(FontWeights.SemiBold, 14);
    }

    /// <summary>Applies the shared text styling (weight/size live with the style, not the run).</summary>
    private PopupLabel Styled(FontWeight weight, double fontSize)
    {
        var text = (TextBlock)Child;
        text.FontWeight = weight;
        text.FontSize = fontSize;
        return this;
    }

    /// <summary>
    /// Plays the popup's life: rise by <paramref name="risePx"/> while fading to 0 over
    /// <paramref name="durationMs"/>. Returns a task that completes when both finished
    /// — the board removes the label then. A duration of 0 snaps to invisible.
    /// </summary>
    public Task PlayAsync(int durationMs, double risePx)
    {
        if (durationMs <= 0)
        {
            Opacity = 0;
            return Task.CompletedTask;
        }

        Task rise;
        if (risePx == 0)
        {
            rise = Task.CompletedTask; // banners fade in place, no rise
        }
        else
        {
            var top = Canvas.GetTop(this);
            if (double.IsNaN(top))
                top = 0;
            rise = Animate(this, Canvas.TopProperty, top - risePx, durationMs, RiseEase);
        }

        var fade = Animate(this, OpacityProperty, 0, durationMs, FadeEase);
        return Task.WhenAll(rise, fade);
    }

    /// <summary>
    /// Completes every running animation at its final value immediately (the skip /
    /// popup-sweep fast path): clocks stopped, final values written as locals,
    /// awaiting tasks resolved. No-op for a popup at rest.
    /// </summary>
    public void FastForward()
    {
        while (_pending.Count > 0)
            _pending[0].Finish();
    }

    /// <summary>
    /// Animates one double property from its current value to <paramref name="to"/> and
    /// returns a task completing with the animation — the same contract as
    /// <see cref="TileView"/>'s helper.
    /// </summary>
    private Task Animate(IAnimatable owner, DependencyProperty property, double to, int durationMs, IEasingFunction ease)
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
}
