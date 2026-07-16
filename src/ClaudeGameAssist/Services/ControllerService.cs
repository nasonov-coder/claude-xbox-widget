using System.Runtime.InteropServices;

namespace ClaudeGameAssist;

/// <summary>
/// Watches all XInput controllers for a button chord (default Back+RB) so the
/// widget can be summoned from the couch without a keyboard.
/// </summary>
public class ControllerService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    private static extern int XInputGetState(int userIndex, out XINPUT_STATE state);

    public static readonly Dictionary<string, ushort> ButtonMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DPadUp"] = 0x0001, ["DPadDown"] = 0x0002, ["DPadLeft"] = 0x0004, ["DPadRight"] = 0x0008,
        ["Start"] = 0x0010, ["Menu"] = 0x0010,
        ["Back"] = 0x0020, ["View"] = 0x0020,
        ["LThumb"] = 0x0040, ["RThumb"] = 0x0080,
        ["LB"] = 0x0100, ["RB"] = 0x0200,
        ["A"] = 0x1000, ["B"] = 0x2000, ["X"] = 0x4000, ["Y"] = 0x8000,
    };

    public event Action? ChordPressed;

    private ushort _chordMask;
    private bool _held;
    private bool _available = true;

    public void SetChord(string chord)
    {
        ushort mask = 0;
        foreach (var part in chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ButtonMap.TryGetValue(part, out var button)) mask |= button;
        }
        _chordMask = mask;
    }

    public void Poll()
    {
        if (!_available || _chordMask == 0) return;

        bool anyDown = false;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out var state) != 0) continue;
                if ((state.Gamepad.wButtons & _chordMask) == _chordMask)
                {
                    anyDown = true;
                    break;
                }
            }
        }
        catch (DllNotFoundException) { _available = false; return; }
        catch (EntryPointNotFoundException) { _available = false; return; }

        if (anyDown && !_held)
        {
            _held = true;
            ChordPressed?.Invoke();
        }
        else if (!anyDown)
        {
            _held = false;
        }
    }
}
