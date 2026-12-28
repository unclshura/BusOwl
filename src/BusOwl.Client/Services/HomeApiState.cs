namespace BusOwl.Client.Services;

/// <summary>
/// Tracks API loading and error state so the UI can show a spinner or error indicator.
/// </summary>
public sealed class HomeApiState
{
    private bool _isActive;
    private bool _hasError;

    public bool IsActive
    {
        get => _isActive;
        internal set
        {
            if (_isActive != value)
            {
                _isActive = value;
                _hasError = false;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool HasError
    {
        get => _hasError;
        internal set
        {
            if (_hasError != value)
            {
                _hasError = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? Changed;

    /// <summary>Start tracking an in-flight API call.</summary>
    public void CallAPI() => IsActive = true;

    /// <summary>Mark the current API call as completed.</summary>
    public void Complete() => IsActive = false;

    /// <summary>Mark the current API call as failed.</summary>
    public void Fail() => HasError = true;
}
