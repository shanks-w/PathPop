namespace PathPop.Core;

public enum SelectionFailureKind
{
    FrontmostWindowChanged,
    SelectionUnavailable,
    NoText,
    ClipboardFallbackFailed
}

public sealed record SelectionCaptureResult(
    bool IsSuccess,
    string? Text,
    SelectionFailureKind? FailureKind,
    bool UsedClipboardFallback = false)
{
    public static SelectionCaptureResult Success(string text, bool usedClipboardFallback = false) =>
        new(true, text, null, usedClipboardFallback);

    public static SelectionCaptureResult Failure(SelectionFailureKind kind) =>
        new(false, null, kind);
}

public interface IForegroundWindowProvider
{
    nint GetForegroundWindowHandle();
}

public interface IUiaSelectedTextSource
{
    SelectionCaptureResult TryReadSelectedText(nint foregroundWindow);
}

public interface IClipboardFallbackSource
{
    SelectionCaptureResult TryCaptureViaCopy(nint foregroundWindow);
}

/// <summary>
/// Coordinates selected-text capture: tries UI Automation first (zero clipboard mutation).
/// Only if UIA cannot read selection AND the user explicitly opted into clipboard fallback
/// will it attempt backup -> Ctrl+C -> read -> restore.
/// </summary>
public sealed class SelectedTextCoordinator
{
    private readonly IForegroundWindowProvider _foregroundProvider;
    private readonly IUiaSelectedTextSource _uiaSource;
    private readonly IClipboardFallbackSource _clipboardFallbackSource;

    public SelectedTextCoordinator(
        IForegroundWindowProvider foregroundProvider,
        IUiaSelectedTextSource uiaSource,
        IClipboardFallbackSource clipboardFallbackSource)
    {
        _foregroundProvider = foregroundProvider;
        _uiaSource = uiaSource;
        _clipboardFallbackSource = clipboardFallbackSource;
    }

    public SelectionCaptureResult Capture(bool allowClipboardFallback)
    {
        var initialWindow = _foregroundProvider.GetForegroundWindowHandle();
        if (initialWindow == nint.Zero)
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
        }

        var uiaResult = _uiaSource.TryReadSelectedText(initialWindow);
        if (_foregroundProvider.GetForegroundWindowHandle() != initialWindow)
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.FrontmostWindowChanged);
        }

        if (uiaResult.IsSuccess)
        {
            var trimmed = uiaResult.Text?.Trim() ?? string.Empty;
            return trimmed.Length > 0
                ? SelectionCaptureResult.Success(uiaResult.Text!, usedClipboardFallback: false)
                : SelectionCaptureResult.Failure(SelectionFailureKind.NoText);
        }

        // If UIA definitively saw an empty selection (NoText), do not touch clipboard.
        if (uiaResult.FailureKind == SelectionFailureKind.NoText)
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.NoText);
        }

        if (!allowClipboardFallback)
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
        }

        var fallbackResult = _clipboardFallbackSource.TryCaptureViaCopy(initialWindow);
        if (_foregroundProvider.GetForegroundWindowHandle() != initialWindow)
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.FrontmostWindowChanged);
        }

        if (fallbackResult.IsSuccess)
        {
            var trimmed = fallbackResult.Text?.Trim() ?? string.Empty;
            return trimmed.Length > 0
                ? SelectionCaptureResult.Success(fallbackResult.Text!, usedClipboardFallback: true)
                : SelectionCaptureResult.Failure(SelectionFailureKind.NoText);
        }

        return fallbackResult;
    }
}
