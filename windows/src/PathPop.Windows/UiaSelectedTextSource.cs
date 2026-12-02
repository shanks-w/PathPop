using System.Runtime.InteropServices;
using System.Text;
using PathPop.Core;

namespace PathPop.Windows;

internal sealed class Win32ForegroundWindowProvider : IForegroundWindowProvider
{
    public nint GetForegroundWindowHandle() => GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
}

/// <summary>
/// Reads selected text from the focused control via native Windows UI Automation COM interfaces.
/// Never modifies the clipboard and requires no elevated permissions.
/// </summary>
internal sealed class UiaSelectedTextSource : IUiaSelectedTextSource
{
    private const int UiaTextPatternId = 10014;
    private const int UiaTextPattern2Id = 10024;
    private static readonly Guid ClsidCuiAutomation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");

    public SelectionCaptureResult TryReadSelectedText(nint foregroundWindow)
    {
        IUIAutomation? automation = null;
        IUIAutomationElement? focused = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidCuiAutomation);
            if (type is null)
            {
                return SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
            }

            automation = (IUIAutomation?)Activator.CreateInstance(type);
            if (automation is null)
            {
                return SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
            }

            focused = automation.GetFocusedElement();
            if (focused is null)
            {
                return SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
            }

            if (TryReadTextPattern(focused, UiaTextPattern2Id, out var result2))
            {
                return result2;
            }

            if (TryReadTextPattern(focused, UiaTextPatternId, out var result1))
            {
                return result1;
            }

            return SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
        }
        catch (COMException)
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
        }
        catch
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
        }
        finally
        {
            if (focused is not null) Marshal.ReleaseComObject(focused);
            if (automation is not null) Marshal.ReleaseComObject(automation);
        }
    }

    private static bool TryReadTextPattern(
        IUIAutomationElement element,
        int patternId,
        out SelectionCaptureResult result)
    {
        result = SelectionCaptureResult.Failure(SelectionFailureKind.SelectionUnavailable);
        object? patternObj = null;
        IUIAutomationTextRangeArray? ranges = null;

        try
        {
            patternObj = element.GetCurrentPattern(patternId);
            if (patternObj is not IUIAutomationTextPattern textPattern)
            {
                return false;
            }

            ranges = textPattern.GetSelection();
            if (ranges is null)
            {
                return false;
            }

            var count = ranges.Length;
            if (count <= 0)
            {
                result = SelectionCaptureResult.Failure(SelectionFailureKind.NoText);
                return true;
            }

            var sb = new StringBuilder();
            for (var i = 0; i < count; i++)
            {
                IUIAutomationTextRange? range = null;
                try
                {
                    range = ranges.GetElement(i);
                    var text = range?.GetText(8192);
                    if (!string.IsNullOrEmpty(text))
                    {
                        if (sb.Length > 0) sb.AppendLine();
                        sb.Append(text);
                    }
                }
                finally
                {
                    if (range is not null) Marshal.ReleaseComObject(range);
                }
            }

            var collected = sb.ToString();
            result = string.IsNullOrWhiteSpace(collected)
                ? SelectionCaptureResult.Failure(SelectionFailureKind.NoText)
                : SelectionCaptureResult.Success(collected, usedClipboardFallback: false);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (ranges is not null) Marshal.ReleaseComObject(ranges);
            if (patternObj is not null) Marshal.ReleaseComObject(patternObj);
        }
    }

    [ComImport]
    [Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        int CompareElements(nint el1, nint el2);
        int CompareRuntimeIds(nint runtimeId1, nint runtimeId2);
        nint GetRootElement();
        nint ElementFromHandle(nint hwnd);
        nint ElementFromPoint(long pt);
        IUIAutomationElement? GetFocusedElement();
    }

    [ComImport]
    [Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        nint GetRuntimeId();
        nint FindFirst(int scope, nint condition);
        nint FindAll(int scope, nint condition);
        nint FindFirstBuildCache(int scope, nint condition, nint cacheRequest);
        nint FindAllBuildCache(int scope, nint condition, nint cacheRequest);
        nint BuildUpdatedCache(nint cacheRequest);
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValue(int propertyId);
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValueEx(int propertyId, int ignoreDefaultValue);
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCachedPropertyValue(int propertyId);
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCachedPropertyValueEx(int propertyId, int ignoreDefaultValue);
        nint GetCurrentPatternAs(int patternId, ref Guid riid);
        nint GetCachedPatternAs(int patternId, ref Guid riid);
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object? GetCurrentPattern(int patternId);
    }

    [ComImport]
    [Guid("32EBA289-3583-42C9-9C59-3B6D9A1E9B6A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTextPattern
    {
        nint RangeFromPoint(long pt);
        nint RangeFromChild(nint child);
        IUIAutomationTextRangeArray? GetSelection();
    }

    [ComImport]
    [Guid("CE4AE76A-E717-4C98-81EA-47371D028EB6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTextRangeArray
    {
        int Length { get; }
        IUIAutomationTextRange? GetElement(int index);
    }

    [ComImport]
    [Guid("A543CC6A-F4AE-494B-8239-C814481187A8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTextRange
    {
        nint Clone();
        int Compare(nint range);
        int CompareEndpoints(int srcEndPoint, nint range, int targetEndPoint);
        void ExpandToEnclosingUnit(int textUnit);
        nint FindAttribute(int attr, [MarshalAs(UnmanagedType.Struct)] object val, int backward);
        nint FindText([MarshalAs(UnmanagedType.BStr)] string text, int backward, int ignoreCase);
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetAttributeValue(int attr);
        nint GetBoundingRectangles();
        nint GetEnclosingElement();
        [return: MarshalAs(UnmanagedType.BStr)]
        string? GetText(int maxLength);
    }
}
