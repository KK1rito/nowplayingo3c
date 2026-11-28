using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed class SayoDisplay : IDisposable
{
    private const int ReportSize = 1024;
    private const int PixelOffset = 12;
    private const int ChunkSize = ReportSize - PixelOffset;
    private const byte ReportId = 0x22;
    private const byte AppEcho = 0x04;
    private const byte ScreenInfo = 0x02;
    private const byte ScreenPixels = 0x25;

    private readonly SafeFileHandle handle;
    private readonly EventWaitHandle ioEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
    private readonly byte[] output;
    private readonly byte[] input;

    internal int Width { get; private set; }
    internal int Height { get; private set; }

    private SayoDisplay(SafeFileHandle handle, Native.HidCaps caps)
    {
        this.handle = handle;
        output = new byte[caps.OutputLength];
        input = new byte[caps.InputLength];
    }

    internal static SayoDisplay Open()
    {
        Guid hid;
        Native.HidD_GetHidGuid(out hid);
        IntPtr devices = Native.SetupDiGetClassDevs(ref hid, IntPtr.Zero, IntPtr.Zero, 0x12);
        if (devices == new IntPtr(-1)) throw new IOException("Could not look for the SayoDevice in Windows.");

        bool found = false;
        try
        {
            var descriptor = new Native.DeviceInterfaceData();
            descriptor.Size = Marshal.SizeOf(descriptor);
            for (uint index = 0; Native.SetupDiEnumDeviceInterfaces(devices, IntPtr.Zero, ref hid, index, ref descriptor); index++)
            {
                string path = ReadDevicePath(devices, ref descriptor);
                if (path == null || path.IndexOf("vid_8089&pid_0009", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var handle = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
                IntPtr parsed;
                if (handle.IsInvalid || !Native.HidD_GetPreparsedData(handle, out parsed))
                {
                    handle.Dispose();
                    continue;
                }

                Native.HidCaps caps;
                try
                {
                    if (Native.HidP_GetCaps(parsed, out caps) != 0x00110000 || caps.UsagePage != 0xFF12 || caps.Usage != 2 ||
                        caps.InputLength < ReportSize || caps.OutputLength < ReportSize)
                    {
                        handle.Dispose();
                        continue;
                    }
                }
                finally { Native.HidD_FreePreparsedData(parsed); }

                found = true;
                var display = new SayoDisplay(handle, caps);
                try
                {
                    display.ReadSize();
                    return display;
                }
                catch (IOException) { display.Dispose(); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(devices); }

        if (found) throw new IOException("The SayoDevice display did not respond. Reconnect it over USB.");
        throw new IOException("Waiting for the SayoDevice O3C. Connect it over USB and check that USB Speed is set to 8000 Hz.");
    }

    private static string ReadDevicePath(IntPtr devices, ref Native.DeviceInterfaceData descriptor)
    {
        int size;
        Native.SetupDiGetDeviceInterfaceDetail(devices, ref descriptor, IntPtr.Zero, 0, out size, IntPtr.Zero);
        if (size <= 4) return null;
        IntPtr data = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(data, IntPtr.Size == 8 ? 8 : 6);
            if (!Native.SetupDiGetDeviceInterfaceDetail(devices, ref descriptor, data, size, out size, IntPtr.Zero))
                return null;
            return Marshal.PtrToStringUni(IntPtr.Add(data, 4));
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private void ReadSize()
    {
        WriteHeader(output, AppEcho, ScreenInfo, 0);
        Transfer(output, true, 600);
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 600)
        {
            int count = Transfer(input, false, 600 - (int)timer.ElapsedMilliseconds);
            if (count < 12 || input[0] != ReportId || input[1] != AppEcho || input[6] != ScreenInfo)
                continue;

            Width = input[8] | (input[9] << 8);
            Height = input[10] | (input[11] << 8);
            if (Width >= 32 && Width <= 1024 && Height >= 24 && Height <= 1024)
                return;
            break;
        }
        throw new IOException("Could not read the SayoDevice display resolution.");
    }

    internal void Send(byte[] pixels)
    {
        for (int offset = 0; offset < pixels.Length; offset += ChunkSize)
        {
            int length = Math.Min(ChunkSize, pixels.Length - offset);
            output[8] = (byte)offset;
            output[9] = (byte)(offset >> 8);
            output[10] = (byte)(offset >> 16);
            output[11] = (byte)(offset >> 24);
            Buffer.BlockCopy(pixels, offset, output, PixelOffset, length);
            Array.Clear(output, PixelOffset + length, output.Length - PixelOffset - length);
            WriteHeader(output, AppEcho, ScreenPixels, length + 4);
            Transfer(output, true, 500);
        }
    }

    // Packet layout from https://github.com/SayoGroup/SayoDeviceStreamingAssistant.
    private static void WriteHeader(byte[] report, byte echo, byte command, int payloadLength)
    {
        report[0] = ReportId;
        report[1] = echo;
        report[2] = report[3] = 0;
        report[4] = (byte)(payloadLength + 4);
        report[5] = (byte)((payloadLength + 4) >> 8);
        report[6] = command;
        report[7] = 0;
        int sum = 0;
        for (int i = 0; i < payloadLength + 8; i += 2)
            sum += report[i] | (report[i + 1] << 8);
        report[2] = (byte)sum;
        report[3] = (byte)(sum >> 8);
    }

    private unsafe int Transfer(byte[] report, bool write, int timeoutMs)
    {
        ioEvent.Reset();
        var operation = new NativeOverlapped();
        operation.EventHandle = ioEvent.SafeWaitHandle.DangerousGetHandle();
        int count;
        fixed (byte* data = report)
        {
            bool done = write
                ? Native.WriteFile(handle, data, report.Length, out count, &operation)
                : Native.ReadFile(handle, data, report.Length, out count, &operation);
            if (!done)
            {
                int error = Marshal.GetLastWin32Error();
                if (error != 997) throw TransferError(error);
                if (!ioEvent.WaitOne(timeoutMs))
                {
                    Native.CancelIoEx(handle, &operation);
                    Native.GetOverlappedResult(handle, &operation, out count, true);
                    throw new IOException("The USB transfer to the display timed out.");
                }
            }
            if (!Native.GetOverlappedResult(handle, &operation, out count, false))
                throw TransferError(Marshal.GetLastWin32Error());
        }
        if (write && count != report.Length) throw new IOException("The USB transfer to the display was incomplete.");
        return count;
    }

    private static IOException TransferError(int error)
    {
        return new IOException("The display's USB connection was interrupted (Windows error " + error + ").", new Win32Exception(error));
    }

    public void Dispose()
    {
        handle.Dispose();
        ioEvent.Dispose();
    }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct DeviceInterfaceData
        {
            internal int Size;
            internal Guid ClassGuid;
            internal int Flags;
            internal IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, Size = 64)]
        internal struct HidCaps
        {
            internal ushort Usage;
            internal ushort UsagePage;
            internal ushort InputLength;
            internal ushort OutputLength;
            internal ushort FeatureLength;
        }

        [DllImport("hid.dll")]
        internal static extern void HidD_GetHidGuid(out Guid guid);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool HidD_FreePreparsedData(IntPtr data);

        [DllImport("hid.dll")]
        internal static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr window, int flags);

        [DllImport("setupapi.dll")]
        internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, uint member, ref DeviceInterfaceData descriptor);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        internal static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref DeviceInterfaceData descriptor, IntPtr detail, int size, out int requiredSize, IntPtr device);

        [DllImport("setupapi.dll")]
        internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool WriteFile(SafeFileHandle handle, byte* data, int size, out int count, NativeOverlapped* operation);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool ReadFile(SafeFileHandle handle, byte* data, int size, out int count, NativeOverlapped* operation);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool GetOverlappedResult(SafeFileHandle handle, NativeOverlapped* operation, out int count, bool wait);

        [DllImport("kernel32.dll")]
        internal static extern unsafe bool CancelIoEx(SafeFileHandle handle, NativeOverlapped* operation);
    }

}
