namespace WinSpace.Core;

public enum BadgeRelease
{
    None,
    Click,
    Drop,
}

/// <summary>
/// Press / move / release tracking for the text-box badge: a small move is still a click,
/// a bigger one is a drag that ends in a drop. Release decides before anything resets the state,
/// so losing the mouse capture as part of letting go can't turn a drop into a click.
/// </summary>
public sealed class BadgeDrag
{
    public const int Threshold = 4;

    private bool _pressed;

    public bool IsDragging { get; private set; }

    public void Press()
    {
        _pressed = true;
        IsDragging = false;
    }

    /// <summary>The cursor moved by (dx, dy) since the press. True when the badge should follow it.</summary>
    public bool Move(int dx, int dy)
    {
        if (!_pressed) return false;
        if (!IsDragging && Math.Abs(dx) + Math.Abs(dy) < Threshold) return false;
        IsDragging = true;
        return true;
    }

    public BadgeRelease Release()
    {
        if (!_pressed) return BadgeRelease.None;
        var result = IsDragging ? BadgeRelease.Drop : BadgeRelease.Click;
        _pressed = false;
        IsDragging = false;
        return result;
    }

    /// <summary>Capture lost without a release (another window took the mouse): cancel.</summary>
    public void Cancel()
    {
        _pressed = false;
        IsDragging = false;
    }
}
