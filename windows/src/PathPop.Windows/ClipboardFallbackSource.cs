using System.Runtime.InteropServices;
using PathPop.Core;

namespace PathPop.Windows;

/// <summary>
/// Optional fallback for apps (e.g. some Electron/browser/terminal views) that do not expose
/// UI Automation TextPattern. Only runs when explicitly enabled by the user.
/// Backs up text clipboard, sends Ctrl+C, reads the copied selection, and restores the original
/// clipboard unless another process wrote to it in the meantime.
/// </summary>
internal sealed class ClipboardFallbackSource : IClipboardFallbackSource
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const ushort VkControl = 0x11;
    private const ushort VkMenu = 0x12;
    private const ushort VkShift = 0x10;
    private const ushort VkLWin = 0x5B;
    private const ushort VkRWin = 0x5C;
    private const ushort VkC = 0x43;

    public SelectionCaptureResult TryCaptureViaCopy(nint foregroundWindow)
    {
        string? savedText = null;
        var hadText = false;
        var initialSeq = GetClipboardSequenceNumber();

        try
        {
            if (Clipboard.ContainsText())
            {
                savedText = Clipboard.GetText();
                hadText = true;
            }
        }
        catch
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.ClipboardFallbackFailed);
        }

        // Release any held hotkey modifiers before synthesizing Ctrl+C.
        SendKeyUp(VkMenu, VkShift, VkLWin, VkRWin, VkControl);
        Thread.Sleep(25);

        if (GetForegroundWindow() != foregroundWindow)
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.FrontmostWindowChanged);
        }

        var seqBeforeCopy = GetClipboardSequenceNumber();
        SendCtrlC();

        // Wait up to 220ms for the target app to update the clipboard.
        uint seqAfterCopy = seqBeforeCopy;
        for (var i = 0; i < 11; i++)
        {
            Thread.Sleep(20);
            seqAfterCopy = GetClipboardSequenceNumber();
            if (seqAfterCopy != seqBeforeCopy)
            {
                break;
            }
        }

        if (seqAfterCopy == seqBeforeCopy)
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.NoText);
        }

        string? copiedText = null;
        try
        {
            if (Clipboard.ContainsText())
            {
                copiedText = Clipboard.GetText();
            }
        }
        catch
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.ClipboardFallbackFailed);
        }
        finally
        {
            // Only restore if no other application wrote to the clipboard after our Ctrl+C.
            if (hadText && savedText is not null && GetClipboardSequenceNumber() == seqAfterCopy && seqBeforeCopy == initialSeq)
            {
                try
                {
                    Clipboard.SetText(savedText);
                }
                catch
                {
                    // Best-effort restore
                }
            }
        }

        if (string.IsNullOrWhiteSpace(copiedText))
        {
            return SelectionCaptureResult.Failure(SelectionFailureKind.NoText);
        }

        return SelectionCaptureResult.Success(copiedText, usedClipboardFallback: true);
    }

    private static void SendKeyUp(params ushort[] virtualKeys)
    {
        var inputs = new Input[virtualKeys.Length];
        for (var i = 0; i < virtualKeys.Length; i++)
        {
            inputs[i] = new Input
            {
                Type = InputKeyboard,
                Data = new InputUnion
                {
                    Keyboard = new KeyboardInput
                    {
                        VirtualKey = virtualKeys[i],
                        Flags = KeyEventFKeyUp
                    }
                }
            };
        }

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static void SendCtrlC()
    {
        var inputs = new Input[]
        {
            MakeKeyInput(VkControl, 0),
            MakeKeyInput(VkC, 0),
            MakeKeyInput(VkC, KeyEventFKeyUp),
            MakeKeyInput(VkControl, KeyEventFKeyUp)
        };

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static Input MakeKeyInput(ushort vk, uint flags) => new()
    {
        Type = InputKeyboard,
        Data = new InputUnion
        {
            Keyboard = new KeyboardInput
            {
                VirtualKey = vk,
                Flags = flags
            }
        }
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint Msg;
        public ushort ParamL;
        public ushort ParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
}
