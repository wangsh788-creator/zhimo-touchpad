using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace ZhiMo
{
    internal enum ContactPhase { Up, Down, Ignore }

    internal struct Contact
    {
        internal readonly ContactPhase Phase;
        internal readonly int Id;
        internal readonly double X, Y;
        internal Contact(ContactPhase phase, int id = 0, double x = 0, double y = 0)
        {
            Phase = phase; Id = id; X = x; Y = y;
        }
    }

    // All lengths, contact slots and coordinate bounds come from the HID descriptor.
    // A HIDP_DATA index describes a field, not the byte offset in a report.
    internal sealed class PadDevice
    {
        private const int HidOk = 0x00110000;
        private const int CapSize = 72;
        private const uint PreparsedData = 0x20000005, DeviceInfo = 0x2000000b;
        private const uint RawInput = 0x10000003;
        private const int HeaderSize = 24;  // RAWINPUTHEADER, x64 build
        private const ushort Digitizer = 0x0d, PadUsage = 5;
        private const uint BadSize = uint.MaxValue;

        [StructLayout(LayoutKind.Sequential)]
        private struct RawDevice { public IntPtr Handle; public uint Type; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Registration { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Field { public ushort Index, Reserved; public uint Value; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputDeviceList([Out] RawDevice[] devices, ref uint count, uint size);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputDeviceInfoW(IntPtr device, uint kind, [Out] byte[] bytes, ref uint size);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(ref Registration item, uint count, uint size);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr h, uint kind, [Out] byte[] data, ref uint size, uint header);
        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(byte[] descriptor, [Out] ushort[] caps);
        [DllImport("hid.dll")]
        private static extern int HidP_GetButtonCaps(int kind, [Out] byte[] caps, ref ushort count, byte[] descriptor);
        [DllImport("hid.dll")]
        private static extern int HidP_GetValueCaps(int kind, [Out] byte[] caps, ref ushort count, byte[] descriptor);
        [DllImport("hid.dll")]
        private static extern int HidP_GetData(int kind, [Out] Field[] fields, ref uint count, byte[] descriptor,
                                               byte[] report, uint length);

        internal sealed class Slot
        {
            internal int Tip = -1, Confidence = -1, Identifier = -1, X = -1, Y = -1;
            internal int X0, X1, Y0, Y1, Width, Height;
            internal byte ReportId;
            internal bool Valid => Tip >= 0 && X >= 0 && Y >= 0 && X1 > X0 && Y1 > Y0;
        }

        internal byte[] Descriptor { get; private set; }
        internal IntPtr Handle { get; private set; }
        internal Slot[] Slots { get; private set; }
        internal int CountIndex { get; private set; } = -1;
        internal int ReportSize => report.Length;
        internal int RangeX => Slots[0].X1 - Slots[0].X0;
        internal int RangeY => Slots[0].Y1 - Slots[0].Y0;
        internal double Aspect
        {
            get
            {
                var slot = Slots[0];
                double ratio = slot.Height > 0 && slot.Width > 0 ?
                    (double)slot.Width / slot.Height : (double)RangeX / RangeY;
                return ratio >= 0.65 && ratio <= 3 ? ratio : 12.0 / 7;
            }
        }

        private Field[] fields;
        private uint[] values;
        private byte[] report;

        // Register only the touchpad collection and only for a foreground writing session.
        internal static bool Register(IntPtr hwnd)
        {
            var item = new Registration { Page = Digitizer, Usage = PadUsage,
                Target = hwnd, Flags = hwnd == IntPtr.Zero ? 1u : 0u };
            return RegisterRawInputDevices(ref item, 1, (uint)Marshal.SizeOf(typeof(Registration)));
        }

        internal static List<PadDevice> Discover()
        {
            var found = new List<PadDevice>();
            uint count = 0, size = (uint)Marshal.SizeOf(typeof(RawDevice));
            if (IntPtr.Size != 8 || GetRawInputDeviceList(null, ref count, size) == BadSize || count > 4096)
                return found;
            var devices = new RawDevice[count];
            uint actual = GetRawInputDeviceList(devices, ref count, size);
            if (actual == BadSize) return found;
            for (int i = 0; i < actual; i++)
            {
                if (devices[i].Type != 2) continue;
                var pad = new PadDevice { Handle = devices[i].Handle };
                if (pad.Load()) found.Add(pad);
            }
            return found;
        }

        private bool Load()
        {
            uint length = 32; // RID_DEVICE_INFO
            byte[] info = new byte[length];
            info[0] = (byte)length;
            if (GetRawInputDeviceInfoW(Handle, DeviceInfo, info, ref length) == BadSize ||
                BitConverter.ToUInt16(info, 20) != Digitizer || BitConverter.ToUInt16(info, 22) != PadUsage)
                return false;
            length = 0;
            if (GetRawInputDeviceInfoW(Handle, PreparsedData, null, ref length) == BadSize ||
                length == 0 || length > 1048576) return false;
            Descriptor = new byte[length];
            if (GetRawInputDeviceInfoW(Handle, PreparsedData, Descriptor, ref length) == BadSize) return false;
            var caps = new ushort[32]; // HIDP_CAPS in hidpi.h
            if (HidP_GetCaps(Descriptor, caps) != HidOk || caps[2] < 2 || caps[25] == 0) return false;
            report = new byte[caps[2]];
            fields = new Field[caps[25]];
            values = new uint[caps[25]];
            var byLink = new SortedDictionary<ushort, Slot>();
            if (!LoadFields(byLink, caps[23], true) || !LoadFields(byLink, caps[24], false)) return false;
            Slots = byLink.Values.Where(s => s.Valid).ToArray();
            return Slots.Length > 0;
        }

        private bool LoadFields(SortedDictionary<ushort, Slot> byLink, ushort n, bool button)
        {
            if (n == 0) return false;
            // HIDP_BUTTON_CAPS and HIDP_VALUE_CAPS share the same size and range union.
            var caps = new byte[CapSize * n];
            int status = button ? HidP_GetButtonCaps(0, caps, ref n, Descriptor)
                                : HidP_GetValueCaps(0, caps, ref n, Descriptor);
            if (status != HidOk) return false;
            for (int i = 0; i < n; i++)
            {
                int offset = i * CapSize;
                ushort page = BitConverter.ToUInt16(caps, offset);
                ushort link = BitConverter.ToUInt16(caps, offset + 6);
                int min = BitConverter.ToUInt16(caps, offset + 56);
                int max = caps[offset + 12] == 0 ? min : BitConverter.ToUInt16(caps, offset + 58);
                int first = BitConverter.ToUInt16(caps, offset + 68);
                if (page != 1 && page != Digitizer) continue;
                if (!byLink.TryGetValue(link, out var slot)) byLink.Add(link, slot = new Slot());
                for (int u = min; u <= max && u <= 0x54; u++)
                {
                    int index = first + u - min;
                    if (index >= values.Length) break;
                    if (page == Digitizer)
                    {
                        if (u == 0x42) slot.Tip = index;
                        if (u == 0x47) slot.Confidence = index;
                        if (u == 0x51) slot.Identifier = index;
                        if (u == 0x54) CountIndex = index;
                    }
                    if (page != 1 || button || (u != 0x30 && u != 0x31)) continue;
                    int lo = BitConverter.ToInt32(caps, offset + 40), hi = BitConverter.ToInt32(caps, offset + 44);
                    int physical = BitConverter.ToInt32(caps, offset + 52) - BitConverter.ToInt32(caps, offset + 48);
                    slot.ReportId = caps[offset + 2];
                    if (u == 0x30) { slot.X = index; slot.X0 = lo; slot.X1 = hi; slot.Width = physical; }
                    else { slot.Y = index; slot.Y0 = lo; slot.Y1 = hi; slot.Height = physical; }
                }
            }
            return true;
        }

        internal static byte[] ReadInput(IntPtr handle)
        {
            uint size = 0;
            if (GetRawInputData(handle, RawInput, null, ref size, HeaderSize) == BadSize ||
                size < HeaderSize + 8 || size > 1048576) return null;
            var raw = new byte[size];
            return GetRawInputData(handle, RawInput, raw, ref size, HeaderSize) == raw.Length ? raw : null;
        }

        internal static void Dispatch(IList<PadDevice> devices, byte[] raw, Action<Contact> receive)
        {
            if (raw == null || raw.Length < HeaderSize + 8 || BitConverter.ToUInt32(raw, 0) != 2) return;
            IntPtr handle = new IntPtr(BitConverter.ToInt64(raw, 8));
            var pad = devices.FirstOrDefault(p => p.Handle == handle);
            if (pad == null && handle == IntPtr.Zero && devices.Count == 1) pad = devices[0];
            if (pad == null) return;
            int size = BitConverter.ToInt32(raw, HeaderSize), count = BitConverter.ToInt32(raw, HeaderSize + 4);
            int start = HeaderSize + 8;
            if (size < 1 || size > pad.ReportSize || count < 1 || count > (raw.Length - start) / size) return;
            for (int i = 0; i < count; i++)
            {
                if (size < pad.ReportSize) Array.Clear(pad.report, 0, pad.ReportSize);
                Buffer.BlockCopy(raw, start + size * i, pad.report, 0, size);
                if (pad.Decode(out var c)) receive(c);
            }
        }

        private bool Decode(out Contact contact)
        {
            contact = new Contact(ContactPhase.Up);
            if (!Slots.Any(s => s.ReportId == report[0])) return false;
            uint count = (uint)fields.Length;
            if (HidP_GetData(0, fields, ref count, Descriptor, report, (uint)report.Length) != HidOk) return false;
            Array.Clear(values, 0, values.Length);
            for (int i = 0; i < count; i++)
                if (fields[i].Index < values.Length) values[fields[i].Index] = fields[i].Value;

            // Multi-touch gestures and contacts rejected by the pad never connect two ink strokes.
            if (CountIndex >= 0 && values[CountIndex] > 1)
            {
                contact = new Contact(ContactPhase.Ignore);
                return true;
            }
            Slot active = null;
            foreach (var s in Slots)
            {
                if (s.ReportId != report[0] || (values[s.Tip] & 1) == 0) continue;
                if (active != null || (s.Confidence >= 0 && (values[s.Confidence] & 1) == 0))
                {
                    contact = new Contact(ContactPhase.Ignore);
                    return true;
                }
                active = s;
            }
            if (active == null) return true;
            double x = ((int)values[active.X] - active.X0) / (double)(active.X1 - active.X0);
            double y = ((int)values[active.Y] - active.Y0) / (double)(active.Y1 - active.Y0);
            if (x < 0 || x > 1 || y < 0 || y > 1)
            {
                contact = new Contact(ContactPhase.Ignore);
                return true;
            }
            contact = new Contact(ContactPhase.Down, active.Identifier < 0 ? 0 : (int)values[active.Identifier], x, y);
            return true;
        }
    }
}
