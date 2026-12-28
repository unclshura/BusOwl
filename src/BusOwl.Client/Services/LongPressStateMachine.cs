namespace BusOwl.Client.Services;

/// <summary>
/// Tracks pointer press/move/release/cancel for slot buttons so a 550ms long-press
/// opens the slot editor without triggering a subsequent click activation.
/// </summary>
public sealed class LongPressStateMachine
{
    public const int DefaultThresholdMs = 550;
    public const double MovementTolerancePx = 10.0;

    private int? _activeSlotIndex;
    private double _startX;
    private double _startY;
    private bool _longPressTriggered;
    private bool _suppressNextClick;

    public bool IsPending => _activeSlotIndex.HasValue && !_longPressTriggered;

    public void BeginPress(int slotIndex, double clientX, double clientY)
    {
        _activeSlotIndex = slotIndex;
        _startX = clientX;
        _startY = clientY;
        _longPressTriggered = false;
        _suppressNextClick = false;
    }

    /// <summary>
    /// Returns true if movement exceeded tolerance and the pending press was cancelled.
    /// </summary>
    public bool Move(double clientX, double clientY)
    {
        if (!_activeSlotIndex.HasValue || _longPressTriggered)
        {
            return false;
        }

        var dx = clientX - _startX;
        var dy = clientY - _startY;
        if ((dx * dx) + (dy * dy) > MovementTolerancePx * MovementTolerancePx)
        {
            Cancel();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Marks the long-press timer as elapsed for the given slot.
    /// Returns true only if the press is still active for that slot.
    /// </summary>
    public bool TryTriggerLongPress(int slotIndex)
    {
        if (_activeSlotIndex != slotIndex || _longPressTriggered)
        {
            return false;
        }

        _longPressTriggered = true;
        _suppressNextClick = true;
        return true;
    }

    public void EndPress()
    {
        _activeSlotIndex = null;
        _longPressTriggered = false;
    }

    public void Cancel()
    {
        _activeSlotIndex = null;
        _longPressTriggered = false;
        _suppressNextClick = false;
    }

    /// <summary>
    /// Returns true if the click should be ignored because long-press already handled it.
    /// </summary>
    public bool ConsumeClickSuppression()
    {
        if (!_suppressNextClick)
        {
            return false;
        }

        _suppressNextClick = false;
        return true;
    }
}
