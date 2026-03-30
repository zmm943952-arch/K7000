using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace USB2IICDebugProbe
{
    internal static class Program
    {
        private const int MaxDeviceCount = 20;
        private const int IicIndex = 0;
        private const int ClockHz = 100_000;
        private const int TimeoutMs = 1000;
        private const int SlaveAddress = 0x12;

        private static readonly byte[] EnterCommand = { 0xF0, 0x00, 0x53, 0x48, 0x41, 0x52, 0x50, 0xC0, 0xD2 };
        private static readonly byte[] StatusCommand = { 0xF0, 0x00, 0x10 };

        private static int Main(string[] args)
        {
            SetDllDirectory(@"C:\Program Files\USB2XXX\USB2XXX Software");

            var handles = new int[MaxDeviceCount];
            var scanCount = Native.USB_ScanDevice(handles);
            Console.WriteLine($"ScanCount={scanCount}");
            if (scanCount <= 0)
            {
                return 1;
            }

            var deviceHandle = handles[0];
            Console.WriteLine($"OpenHandle={deviceHandle}");
            if (!Native.USB_OpenDevice(deviceHandle))
            {
                Console.WriteLine("OpenDevice failed");
                return 2;
            }

            try
            {
                var deviceInfo = new Native.DeviceInfo();
                var functionText = new StringBuilder(256);
                var infoOk = Native.DEV_GetDeviceInfo(deviceHandle, ref deviceInfo, functionText);
                Console.WriteLine($"GetInfo={infoOk}; Func={functionText}");

                var config = new Native.IicConfig
                {
                    ClockSpeedHz = ClockHz,
                    OwnAddr = 0,
                    Master = 1,
                    AddrBits = 7,
                    EnablePu = 1
                };

                var initResult = Native.IIC_Init(deviceHandle, IicIndex, ref config);
                Console.WriteLine($"IIC_Init={initResult}");
                if (initResult != 0)
                {
                    return 3;
                }

                var scanAddrs = new short[128];
                var addrCount = Native.IIC_GetSlaveAddr(deviceHandle, IicIndex, scanAddrs);
                Console.WriteLine($"IIC_GetSlaveAddr={addrCount}");
                if (addrCount > 0)
                {
                    for (var i = 0; i < addrCount; i++)
                    {
                        Console.Write(scanAddrs[i].ToString("X2") + " ");
                    }

                    Console.WriteLine();
                }

                var writeEnter = Native.IIC_WriteBytes(deviceHandle, IicIndex, SlaveAddress, EnterCommand, EnterCommand.Length, TimeoutMs);
                Console.WriteLine($"WriteEnter={writeEnter}");
                if (writeEnter != 0)
                {
                    return 4;
                }

                Thread.Sleep(500);

                for (var i = 0; i < 10; i++)
                {
                    var writeStatus = Native.IIC_WriteBytes(deviceHandle, IicIndex, SlaveAddress, StatusCommand, StatusCommand.Length, TimeoutMs);
                    Console.WriteLine($"WriteStatus[{i}]={writeStatus}");
                    if (writeStatus != 0)
                    {
                        return 5;
                    }

                    Thread.Sleep(10);
                    var readBuffer = new byte[4];
                    var readResult = Native.IIC_ReadBytes(deviceHandle, IicIndex, SlaveAddress, readBuffer, readBuffer.Length, TimeoutMs);
                    Console.WriteLine($"Read[{i}]={readResult}; Data={BitConverter.ToString(readBuffer).Replace("-", " ")}");
                    if (readResult != 0)
                    {
                        return 6;
                    }

                    if (readBuffer.Length >= 3 && readBuffer[2] == 0xC0)
                    {
                        Console.WriteLine("Matched debug mode");
                        return 0;
                    }

                    Thread.Sleep(100);
                }

                Console.WriteLine("No match");
                return 7;
            }
            finally
            {
                Native.USB_CloseDevice(deviceHandle);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetDllDirectory(string lpPathName);

        private static class Native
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

            [StructLayout(LayoutKind.Sequential)]
            internal struct IicConfig
            {
                public uint ClockSpeedHz;
                public ushort OwnAddr;
                public byte Master;
                public byte AddrBits;
                public byte EnablePu;
            }

            [DllImport("USB2XXX.dll")]
            internal static extern int USB_ScanDevice(int[] deviceHandles);

            [DllImport("USB2XXX.dll")]
            internal static extern bool USB_OpenDevice(int deviceHandle);

            [DllImport("USB2XXX.dll")]
            internal static extern bool USB_CloseDevice(int deviceHandle);

            [DllImport("USB2XXX.dll")]
            internal static extern bool DEV_GetDeviceInfo(int deviceHandle, ref DeviceInfo deviceInfo, StringBuilder functionText);

            [DllImport("USB2XXX.dll")]
            internal static extern int IIC_Init(int deviceIndex, int iicIndex, ref IicConfig config);

            [DllImport("USB2XXX.dll")]
            internal static extern int IIC_GetSlaveAddr(int deviceIndex, int iicIndex, short[] slaveAddressBuffer);

            [DllImport("USB2XXX.dll")]
            internal static extern int IIC_WriteBytes(int deviceIndex, int iicIndex, int slaveAddr, byte[] writeData, int writeLen, int timeoutMs);

            [DllImport("USB2XXX.dll")]
            internal static extern int IIC_ReadBytes(int deviceIndex, int iicIndex, int slaveAddr, byte[] readData, int readLen, int timeoutMs);
        }
    }
}
