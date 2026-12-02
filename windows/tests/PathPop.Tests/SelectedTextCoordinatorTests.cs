using PathPop.Core;
using Xunit;

namespace PathPop.Tests;

public sealed class SelectedTextCoordinatorTests
{
    private sealed class FakeForegroundProvider : IForegroundWindowProvider
    {
        public nint Handle { get; set; } = (nint)100;
        public nint GetForegroundWindowHandle() => Handle;
    }

    private sealed class FakeUiaSource : IUiaSelectedTextSource
    {
        public SelectionCaptureResult NextResult { get; set; } = SelectionCaptureResult.Success(@"C:\tmp\a.txt");
        public Action? OnRead { get; set; }
        public int CallCount { get; private set; }

        public SelectionCaptureResult TryReadSelectedText(nint foregroundWindow)
        {
            CallCount++;
            OnRead?.Invoke();
            return NextResult;
        }
    }

    private sealed class FakeClipboardSource : IClipboardFallbackSource
    {
        public SelectionCaptureResult NextResult { get; set; } = SelectionCaptureResult.Success(@"C:\tmp\fallback.txt", usedClipboardFallback: true);
        public Action? OnRead { get; set; }
        public int CallCount { get; private set; }

        public SelectionCaptureResult TryCaptureViaCopy(nint foregroundWindow)
        {
            CallCount++;
            OnRead?.Invoke();
            return NextResult;
        }
    }

    [Fact]
    public void PrefersUiaAndNeverTouchesClipboardByDefault()
    {
        var fg = new FakeForegroundProvider();
        var uia = new FakeUiaSource();
        var clip = new FakeClipboardSource();
        var coordinator = new SelectedTextCoordinator(fg, uia, clip);

        var ok = coordinator.Capture(allowClipboardFallback: false);
        Assert.True(ok.IsSuccess);
        Assert.False(ok.UsedClipboardFallback);
        Assert.Equal(@"C:\tmp\a.txt", ok.Text);
        Assert.Equal(0, clip.CallCount);

        // When UIA is unavailable and fallback is disabled, never touch clipboard.
        uia.NextResult = SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
        var unavailable = coordinator.Capture(allowClipboardFallback: false);
        Assert.False(unavailable.IsSuccess);
        Assert.Equal(SelectionFailureKind.SelectionUnavailable, unavailable.FailureKind);
        Assert.Equal(0, clip.CallCount);
    }

    [Fact]
    public void UsesClipboardFallbackOnlyWhenEnabledAndUiaUnavailable()
    {
        var fg = new FakeForegroundProvider();
        var uia = new FakeUiaSource
        {
            NextResult = SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable)
        };
        var clip = new FakeClipboardSource();
        var coordinator = new SelectedTextCoordinator(fg, uia, clip);

        var res = coordinator.Capture(allowClipboardFallback: true);
        Assert.True(res.IsSuccess);
        Assert.True(res.UsedClipboardFallback);
        Assert.Equal(@"C:\tmp\fallback.txt", res.Text);
        Assert.Equal(1, clip.CallCount);

        // When UIA definitively reports empty selection (NoText), still do not touch clipboard.
        uia.NextResult = SelectionCaptureResult.Failure(SelectionFailureKind.NoText);
        var noText = coordinator.Capture(allowClipboardFallback: true);
        Assert.False(noText.IsSuccess);
        Assert.Equal(SelectionFailureKind.NoText, noText.FailureKind);
        Assert.Equal(1, clip.CallCount);
    }

    [Fact]
    public void AbortsWhenForegroundWindowChangesDuringCapture()
    {
        var fg = new FakeForegroundProvider { Handle = (nint)100 };
        var uia = new FakeUiaSource
        {
            OnRead = () => fg.Handle = (nint)200
        };
        var clip = new FakeClipboardSource();
        var coordinator = new SelectedTextCoordinator(fg, uia, clip);

        var res = coordinator.Capture(allowClipboardFallback: true);
        Assert.False(res.IsSuccess);
        Assert.Equal(SelectionFailureKind.FrontmostWindowChanged, res.FailureKind);
        Assert.Equal(0, clip.CallCount);
    }
}
