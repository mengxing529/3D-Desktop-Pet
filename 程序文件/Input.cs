using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

internal sealed class DesktopInput : IDisposable
{
    private const int InputMessage = 0x00ff;
    private const uint InputCommand = 0x10000003;
    private readonly HwndSource source;
    private readonly PetCanvas pet, preview;
    internal bool Paused;
    internal readonly System.Collections.Generic.List<PetCanvas> Others=new System.Collections.Generic.List<PetCanvas>();
    private readonly IntPtr buffer;
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf(typeof(RawHeader));

    [StructLayout(LayoutKind.Sequential)]
    private struct RawHeader
    {
        public uint Type, Size;
        public IntPtr Device, Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Device
    {
        public ushort Page, Usage;
        public uint Flags;
        public IntPtr Window;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetKeyNameText(int scanCode, StringBuilder name, int length);

    private static string KeyId(int key, int scan, int flags)
    {
        if (key >= 0x70 && key <= 0x87) return "F" + (key - 0x6f);
        switch (key)
        {
            case 0x5d: return "Menu";
            case 0x14: return "CapsLock";
            case 0xc0: return "Backtick";
            case 0xbd: return "Minus";
            case 0xbb: return "Equal";
            case 0xdb: return "LBracket";
            case 0xdd: return "RBracket";
            case 0xdc: return "Backslash";
            case 0xba: return "Semicolon";
            case 0xde: return "Quote";
            case 0xbc: return "Comma";
            case 0xbe: return "Period";
            case 0xbf: return "Slash";
            default: return KeyName(key, scan, flags);
        }
    }

    internal static string Legend(string id)
    {
        switch (id)
        {
            case "Backtick": return "`";
            case "Minus": return "-";
            case "Equal": return "=";
            case "LBracket": return "[";
            case "RBracket": return "]";
            case "Backslash": return "\\";
            case "Semicolon": return ";";
            case "Quote": return "'";
            case "Comma": return ",";
            case "Period": return ".";
            case "Slash": return "/";
            case "CapsLock": return "Caps";
            case "Backspace": return "⌫";
            case "Space": return "—";
            default: return id;
        }
    }

    private static string KeyName(int key, int scan, int flags)
    {
        if (key >= 0x41 && key <= 0x5A || key >= 0x30 && key <= 0x39) return ((char)key).ToString();
        if (key >= 0x60 && key <= 0x69) return "Num " + (key - 0x60);
        switch (key)
        {
            case 0x08: return "Backspace";
            case 0x09: return "Tab";
            case 0x0d: return (flags & 2) != 0 ? "Num Enter" : "Enter";
            case 0x10: return scan == 0x36 ? "R Shift" : "L Shift";
            case 0x11: return (flags & 2) != 0 ? "R Ctrl" : "L Ctrl";
            case 0x12: return (flags & 2) != 0 ? "R Alt" : "L Alt";
            case 0x1b: return "Esc";
            case 0x20: return "Space";
            case 0x25: return "←";
            case 0x26: return "↑";
            case 0x27: return "→";
            case 0x28: return "↓";
            case 0x5b: return "L Win";
            case 0x5c: return "R Win";
        }
        StringBuilder name = new StringBuilder(48);
        if (scan != 0 && GetKeyNameText((scan << 16) | ((flags & 2) << 23), name, name.Capacity) > 0)
            return name.ToString();
        return ((Forms.Keys)key).ToString();
    }

    public DesktopInput(HwndSource source, PetCanvas pet, PetCanvas preview)
    {
        this.source = source;
        this.pet = pet;
        this.preview = preview;
        uint size = (uint)Marshal.SizeOf(typeof(Device));
        if (!RegisterRawInputDevices(Devices(0x100, source.Handle), 2, size))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        // Keyboard and mouse RAWINPUT packets fit in 48 bytes on x64. HID devices are not registered.
        buffer = Marshal.AllocHGlobal(64);
        source.AddHook(Receive);
    }

    private static Device[] Devices(uint flags, IntPtr window)
    {
        return new[] {
            new Device { Page = 1, Usage = 2, Flags = flags, Window = window },
            new Device { Page = 1, Usage = 6, Flags = flags, Window = window }
        };
    }

    private IntPtr Receive(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == InputMessage && !Paused && (pet.IsVisible || preview.IsVisible || Others.Count>0))
        {
            uint size = 64;
            uint read = GetRawInputData(lParam, InputCommand, buffer, ref size, HeaderSize);
            if (read != uint.MaxValue)
            {
                if (pet.IsVisible) Dispatch(buffer, read, pet);
                if (preview.IsVisible) Dispatch(buffer, read, preview);
                foreach(var other in Others) if(other.IsVisible) Dispatch(buffer,read,other);
            }
        }
        return IntPtr.Zero;
    }

    internal static void Dispatch(IntPtr buffer, uint bytes, PetCanvas pet)
    {
        if (bytes < HeaderSize || pet.Mode==3) return;
        int offset = (int)HeaderSize;
        int type = Marshal.ReadInt32(buffer);
        if (type == 1 && bytes >= HeaderSize + 16)
        {
            int flags = Marshal.ReadInt16(buffer, offset + 2);
            int key = Marshal.ReadInt16(buffer, offset + 6);
            if (key <= 0 || key >= 255) return;
            int scan = Marshal.ReadInt16(buffer, offset);
            string id = KeyId(key, scan, flags);
            pet.SetKey(id, KeyName(key, scan, flags), (flags & 1) == 0);
        }
        else if (type == 0 && bytes >= HeaderSize + 24)
        {
            int buttons = Marshal.ReadInt16(buffer, offset + 4);
            int dx = Marshal.ReadInt32(buffer, offset + 12), dy = Marshal.ReadInt32(buffer, offset + 16);
            if ((Marshal.ReadInt16(buffer, offset) & 1) == 0 && (dx != 0 || dy != 0))
                pet.MoveMouse(dx, dy);
            if ((buttons & 15) != 0) pet.UpdateMouseButtons(buttons);
            if ((buttons & 0x400) != 0) pet.ScrollMouse(Marshal.ReadInt16(buffer,offset+6));
        }
    }

    internal static void Exercise(PetCanvas pet)
    {
        int offset = (int)HeaderSize;
        IntPtr data = Marshal.AllocHGlobal(offset + 24);
        try
        {
            Marshal.Copy(new byte[offset + 24], 0, data, offset + 24);
            Marshal.WriteInt32(data, 0, 1);
            Marshal.WriteInt16(data, offset + 2, 1);
            Marshal.WriteInt16(data, offset + 6, (short)'A');
            Dispatch(data, HeaderSize + 16, pet);
            if (pet.Desk.Held("A")) throw new Exception("Key-up activated typing.");
            Marshal.WriteInt16(data, offset + 2, 0);
            Dispatch(data, HeaderSize + 16, pet);
            Marshal.WriteInt16(data, offset + 2, 2);
            Marshal.WriteInt16(data, offset + 6, 0x11);
            Dispatch(data, HeaderSize + 16, pet);
            double now = pet.Seconds;
            pet.UpdateScene(now + .19);
            if (!pet.Desk.Held("A") || !pet.Desk.Held("R Ctrl") ||
                pet.Desk.KeyLift("A") < .10 || pet.Desk.KeyLift("R Ctrl") < .10)
                throw new Exception("Two keys did not rise independently.");
            Marshal.WriteInt16(data, offset + 2, 1);
            Marshal.WriteInt16(data, offset + 6, (short)'A');
            Dispatch(data, HeaderSize + 16, pet);
            pet.UpdateScene(now + .54);
            if (pet.Desk.Held("A") || pet.Desk.KeyLift("A") != 0 || pet.Desk.KeyLift("R Ctrl") < .10)
                throw new Exception("Released key did not settle independently.");
            Marshal.WriteInt16(data, offset + 2, 3);
            Marshal.WriteInt16(data, offset + 6, 0x11);
            Dispatch(data, HeaderSize + 16, pet);

            Marshal.WriteInt32(data, 0, 0);
            Marshal.WriteInt16(data, offset, 0);
            Marshal.WriteInt32(data, offset + 12, 36);
            Marshal.WriteInt32(data, offset + 16, -30);
            pet.UpdateScene(pet.Seconds);
            Dispatch(data, HeaderSize + 24, pet);
            pet.UpdateScene(pet.Seconds + .065);
            if (pet.Desk.MouseOffset.X >= -.05 || pet.Desk.MouseOffset.Y <= .05)
                throw new Exception("Motion did not follow the character's coordinates.");
            Marshal.WriteInt32(data, offset + 12, 0);
            Marshal.WriteInt32(data, offset + 16, 0);
            Marshal.WriteInt16(data, offset + 4, 1);
            Dispatch(data, HeaderSize + 24, pet);
            pet.UpdateScene(pet.Seconds + .17);
            if (pet.Desk.LeftLift >= 0 || pet.Desk.RightLift != 0)
                throw new Exception("Left mouse button did not depress alone.");
            Marshal.WriteInt16(data, offset + 4, 4);
            Dispatch(data, HeaderSize + 24, pet);
            pet.UpdateScene(pet.Seconds + .18);
            if (pet.Desk.RightLift >= 0 || pet.Desk.LeftLift >= 0)
                throw new Exception("Both mouse buttons did not depress independently.");
            Marshal.WriteInt16(data, offset + 4, 2);
            Dispatch(data, HeaderSize + 24, pet);
            pet.UpdateScene(pet.Seconds + .50);
            if (pet.Desk.LeftHeld || pet.Desk.LeftLift != 0 || !pet.Desk.RightHeld || pet.Desk.RightLift >= 0)
                throw new Exception("Released mouse button did not settle independently.");
            Marshal.WriteInt16(data, offset + 4, 8);
            Dispatch(data, HeaderSize + 24, pet);
            Marshal.WriteInt16(data,offset+4,0x400);
            Marshal.WriteInt16(data,offset+6,120);
            Dispatch(data,HeaderSize+24,pet);
            pet.UpdateScene(pet.Seconds+.72);
            if (pet.Desk.WheelAngle<1) throw new Exception("Wheel motion was lost.");
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    public void Dispose()
    {
        source.RemoveHook(Receive);
        RegisterRawInputDevices(Devices(1, IntPtr.Zero), 2, (uint)Marshal.SizeOf(typeof(Device)));
        Marshal.FreeHGlobal(buffer);
    }
}
