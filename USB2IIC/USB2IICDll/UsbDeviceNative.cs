using System;
using System.Runtime.InteropServices;
using System.Text;

namespace USB2IICDll
{
    internal static class UsbDeviceNative
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct DeviceInfo
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] FirmwareName;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] BuildDate;

            public uint HardwareVersion;
            public uint FirmwareVersion;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
            public uint[] SerialNumber;

            public uint Functions;
        }

        [DllImport("USB2XXX.dll")]
        internal static extern int USB_ScanDevice(int[] deviceHandles);

        [DllImport("USB2XXX.dll")]
        internal static extern bool USB_OpenDevice(int deviceHandle);

        [DllImport("USB2XXX.dll")]
        internal static extern bool USB_CloseDevice(int deviceHandle);

        [DllImport("USB2XXX.dll")]
        internal static extern bool DEV_GetDeviceInfo(int deviceHandle, ref DeviceInfo deviceInfo, StringBuilder functionText);
    }
}
