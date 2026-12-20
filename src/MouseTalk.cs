using System;
using System.Runtime.InteropServices;

namespace JohnBeClippin
{
    // A voice client may consume a side button before GetAsyncKeyState sees
    // it. Observe mouse button transitions on the existing window, including
    // while in the tray. Never suppress or resend input to another app.
    internal sealed class MouseTalk
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Registration
        {
            internal ushort Page, Usage;
            internal uint Flags;
            internal IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MousePacket
        {
            // RAWINPUTHEADER
            internal uint Type, Size;
            internal IntPtr Device, Param;
            // RAWMOUSE. The button union begins at a 4-byte boundary.
            internal ushort Flags, Padding, Buttons, ButtonData;
            internal uint RawButtons;
            internal int X, Y;
            internal uint Extra;
        }

        [DllImport("user32.dll")]
        static extern bool RegisterRawInputDevices(ref Registration registration, uint count, uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputData(IntPtr input, uint command, out MousePacket packet,
            ref uint size, uint headerSize);
        [DllImport("wtsapi32.dll")]
        static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);
        [DllImport("wtsapi32.dll")]
        static extern bool WTSUnRegisterSessionNotification(IntPtr window);

        const uint InputSink = 0x100, DeviceNotify = 0x2000, Unregister = 1;
        const uint ReadInput = 0x10000003;
        static readonly uint PacketSize = (uint)Marshal.SizeOf(typeof(MousePacket));
        static readonly uint HeaderSize = (uint)(8 + 2 * IntPtr.Size);
        internal const int All = (1 << 4) | (1 << 5) | (1 << 6);
        readonly IntPtr[] owner = new IntPtr[3];
        IntPtr target;
        bool sessionNotifications;
        int enabled;
        // Writes are confined to the dispatcher. Only this snapshot is read
        // by the microphone thread, which still checks any required modifiers.
        volatile int pressed;

        internal static int Mask(int combo)
        {
            int vk = combo & 255;
            return vk >= 4 && vk <= 6 ? 1 << vk : 0;
        }

        internal bool Held(int combo) { return (pressed & Mask(combo)) != 0; }

        internal bool Configure(IntPtr window, int mask)
        {
            enabled = mask;
            pressed &= enabled;
            if (mask == 0 && target == IntPtr.Zero || mask != 0 && target == window) return true;
            var registration = new Registration { Page = 1, Usage = 2,
                Target = mask == 0 ? IntPtr.Zero : window,
                Flags = mask == 0 ? Unregister : InputSink | DeviceNotify };
            bool success = RegisterRawInputDevices(ref registration,1,(uint)Marshal.SizeOf(typeof(Registration)));
            if (mask == 0)
            {
                if (sessionNotifications) WTSUnRegisterSessionNotification(target);
                sessionNotifications = false;
                target = IntPtr.Zero;
            }
            else if (success)
            {
                target = window;
                sessionNotifications = WTSRegisterSessionNotification(window,0);
            }
            return success;
        }

        internal void Reset() { pressed = 0; }

        internal void Remove(IntPtr device)
        {
            for (int i = 0; i < owner.Length; i++)
                if (owner[i] == device) pressed &= ~(1 << (4+i));
        }

        internal int Read(IntPtr input)
        {
            if (enabled == 0) return 0;
            MousePacket packet;
            uint size = PacketSize;
            if (GetRawInputData(input,ReadInput,out packet,ref size,HeaderSize) != PacketSize ||
                packet.Type != 0 || packet.Buttons == 0) return 0;
            return Apply(packet.Device,packet.Buttons);
        }

        // RI_MOUSE_BUTTON_3/4/5_DOWN are 0x10, 0x40, 0x100. The adjacent
        // bit releases the button. Ignore movement, wheel and other buttons.
        internal int Apply(IntPtr device, int flags)
        {
            int next = pressed, key = 0;
            for (int vk = 4, down = 0x10; vk <= 6; vk++, down <<= 2)
            {
                int bit = 1 << vk;
                if ((enabled & bit) == 0) continue;
                if ((flags & down) != 0)
                {
                    owner[vk-4] = device;
                    next |= bit;
                    key = vk;
                }
                if ((flags & (down << 1)) != 0 && owner[vk-4] == device)
                    next &= ~bit;
            }
            pressed = next;
            return key;
        }
    }
}
