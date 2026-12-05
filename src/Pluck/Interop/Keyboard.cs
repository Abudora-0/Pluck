using System.Runtime.InteropServices;

namespace Pluck.Interop;

internal static class Keyboard
{
    private const int InputKeyboard = 1;
    private const uint KeyUp = 0x2;
    private const uint Unicode = 0x4;

    private const ushort Control = 0x11;
    private const ushort Return = 0x0D;
    private const ushort A = 0x41;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public int Type;
        public InputUnion Data;
    }

    // The mouse member is the largest and sets the size SendInput expects.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KeyboardInput Key;
        [FieldOffset(0)] public MouseInput Mouse;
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
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nint ExtraInfo;
    }

    public static bool SelectAll() =>
        Send(Key(Control, 0, 0), Key(A, 0, 0), Key(A, 0, KeyUp), Key(Control, 0, KeyUp));

    public static bool Enter() => Send(Key(Return, 0, 0), Key(Return, 0, KeyUp));

    public static bool Type(string text) =>
        Send([.. text.SelectMany(c => new[] { Key(0, c, Unicode), Key(0, c, Unicode | KeyUp) })]);

    private static Input Key(ushort virtualKey, ushort scanCode, uint flags) => new()
    {
        Type = InputKeyboard,
        Data = new InputUnion { Key = new KeyboardInput { VirtualKey = virtualKey, ScanCode = scanCode, Flags = flags } },
    };

    private static bool Send(params Input[] inputs) =>
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
}
