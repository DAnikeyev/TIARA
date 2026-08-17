using System.Windows;
using System.Windows.Media.Animation;

namespace Tiara.App;

/// <summary>
/// One running per-property animation: its completion detaches the handler, stops
/// the clock, writes the final local value and resolves the task.
/// <see cref="Finish"/> does the same on demand — that is how
/// <see cref="TileView.FastForward"/> and <see cref="PopupLabel.FastForward"/> turn a
/// running animation into an instant snap. Works for plain <see cref="DoubleAnimation"/>s
/// and keyframe timelines alike.
/// </summary>
/// <remarks>
/// Extracted from <see cref="TileView"/> in Step 11 so the new <see cref="PopupLabel"/>
/// runs on the identical machinery: every animation in the app is awaitable, snappable
/// and leaves neither a live clock nor a handler behind.
/// </remarks>
internal sealed class PendingAnimation
{
    private readonly IAnimatable _owner;
    private readonly DependencyProperty _property;
    private readonly double _finalValue;
    private readonly AnimationTimeline _animation;
    private readonly List<PendingAnimation> _registry;
    private readonly TaskCompletionSource<bool> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private EventHandler? _completedHandler;

    public PendingAnimation(
        IAnimatable owner, DependencyProperty property, double finalValue,
        AnimationTimeline animation, List<PendingAnimation> registry)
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
