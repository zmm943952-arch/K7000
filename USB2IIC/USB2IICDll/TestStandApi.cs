using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace USB2IICDll
{
    public static class TestStandApi
    {
        private const int MaxDeviceCount = 20;
        private const int DefaultIicIndex = 0;
        private const int DefaultClockHz = 100_000;
        private const int DefaultTimeoutMs = 1000;
        private const int DefaultAddrBits = 7;
        private const bool DefaultEnablePullup = true;
        private const int DebugModeSlaveAddress = 0x12;
        private const int DebugModeInitialWaitMs = 500;
        private const int DebugModePollWaitMs = 100;
        private const int DebugModeReadWaitMs = 10;
        private const int DebugModeMaxWaitMs = 2000;
        private const string VendorDllDirectory = @"C:\Program Files\USB2XXX\USB2XXX Software";

        private static readonly byte[] DebugModeEnterCommand = { 0xF0, 0x00, 0x53, 0x48, 0x41, 0x52, 0x50, 0xC0, 0xD2 };
        private static readonly byte[] DebugModeStatusCommand = { 0xF0, 0x00, 0x10 };

        static TestStandApi()
        {
            EnsureNativeDllSearchPath();
        }

        public static string GetScanTrace()
        {
            EnsureNativeDllSearchPath();
            var handles = new int[MaxDeviceCount];
            var deviceCount = UsbDeviceNative.USB_ScanDevice(handles);
            if (deviceCount <= 0)
            {
                return $"ScanCount={deviceCount}; Handles=<none>; DllDir={VendorDllDirectory}; DllExists={File.Exists(Path.Combine(VendorDllDirectory, "USB2XXX.dll"))}";
            }

            var usedHandles = new string[deviceCount];
            for (var i = 0; i < deviceCount; i++)
            {
                usedHandles[i] = handles[i].ToString();
            }

            return $"ScanCount={deviceCount}; Handles={string.Join(",", usedHandles)}; DllDir={VendorDllDirectory}";
        }

        public static void WriteBytes(int slaveAddr, byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                throw new ArgumentException("Write data is required.", nameof(data));
            }

            ExecuteWithInitializedDevice(deviceHandle =>
            {
                WriteBytesCore(deviceHandle, slaveAddr, data);
            });
        }

        public static byte[] ReadBytes(int slaveAddr, int readLen)
        {
            if (readLen <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(readLen), "Read length must be greater than 0.");
            }

            return ExecuteWithInitializedDevice(deviceHandle => ReadBytesCore(deviceHandle, slaveAddr, readLen));
        }

        public static byte[] WriteReadBytes(int slaveAddr, byte[] writeData, int readLen)
        {
            if (writeData == null || writeData.Length == 0)
            {
                throw new ArgumentException("Write data is required.", nameof(writeData));
            }

            if (readLen <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(readLen), "Read length must be greater than 0.");
            }

            return ExecuteWithInitializedDevice(deviceHandle =>
            {
                var readBuffer = new byte[readLen];
                var result = UsbIicNative.IIC_WriteReadBytes(
                    deviceHandle,
                    DefaultIicIndex,
                    checked((short)slaveAddr),
                    writeData,
                    writeData.Length,
                    readBuffer,
                    readLen,
                    DefaultTimeoutMs);

                EnsureIicSuccess(result, "I2C write-read");
                return readBuffer;
            });
        }

        public static bool EnterAndCheckDebugMode()
        {
            return ExecuteWithInitializedDevice(deviceHandle =>
            {
                var _ = EnterDebugModeInternal(deviceHandle, out var matched);
                return matched;
            });
        }

        public static byte[] EnterDebugModeAndReadRaw()
        {
            return ExecuteWithInitializedDevice(deviceHandle =>
            {
                var lastRead = EnterDebugModeInternal(deviceHandle, out var _);
                return lastRead;
            });
        }

        public static string EnterDebugModeAndReadTrace()
        {
            return ExecuteWithInitializedDevice(deviceHandle =>
            {
                var lastRead = EnterDebugModeInternal(deviceHandle, out var matched, out var trace);
                return string.Join(" | ", trace) + $" | Last={FormatBytes(lastRead)} | Matched={matched}";
            });
        }

        private static void ExecuteWithInitializedDevice(Action<int> action)
        {
            var deviceHandle = OpenFirstDevice();
            try
            {
                InitI2c(deviceHandle);
                action(deviceHandle);
            }
            finally
            {
                CloseDevice(deviceHandle);
            }
        }

        private static T ExecuteWithInitializedDevice<T>(Func<int, T> action)
        {
            var deviceHandle = OpenFirstDevice();
            try
            {
                InitI2c(deviceHandle);
                return action(deviceHandle);
            }
            finally
            {
                CloseDevice(deviceHandle);
            }
        }

        private static int OpenFirstDevice()
        {
            EnsureNativeDllSearchPath();
            var handles = new int[MaxDeviceCount];
            var deviceCount = UsbDeviceNative.USB_ScanDevice(handles);
            if (deviceCount <= 0)
            {
                throw new InvalidOperationException("No USB2IIC device connected.");
            }

            var deviceHandle = handles[0];
            if (!UsbDeviceNative.USB_OpenDevice(deviceHandle))
            {
                throw new InvalidOperationException("Open USB2IIC device failed.");
            }

            return deviceHandle;
        }

        private static void CloseDevice(int deviceHandle)
        {
            UsbDeviceNative.USB_CloseDevice(deviceHandle);
        }

        private static void InitI2c(int deviceHandle)
        {
            var config = new UsbIicNative.IicConfig
            {
                ClockSpeedHz = checked((uint)DefaultClockHz),
                OwnAddr = 0,
                Master = 1,
                AddrBits = checked((byte)DefaultAddrBits),
                EnablePu = DefaultEnablePullup ? (byte)1 : (byte)0
            };

            var result = UsbIicNative.IIC_Init(deviceHandle, DefaultIicIndex, ref config);
            EnsureIicSuccess(result, "Init I2C");
        }

        private static byte[] EnterDebugModeInternal(int deviceHandle, out bool matched)
        {
            return EnterDebugModeInternal(deviceHandle, out matched, out _);
        }

        private static byte[] EnterDebugModeInternal(int deviceHandle, out bool matched, out string[] trace)
        {
            WriteBytesCore(deviceHandle, DebugModeSlaveAddress, DebugModeEnterCommand);
            Thread.Sleep(DebugModeInitialWaitMs);

            var waitedMs = 0;
            var lastRead = Array.Empty<byte>();
            var traceBuffer = new string[(DebugModeMaxWaitMs / DebugModePollWaitMs) + 1];
            var traceIndex = 0;

            while (waitedMs < DebugModeMaxWaitMs)
            {
                Thread.Sleep(DebugModePollWaitMs);
                waitedMs += DebugModePollWaitMs;

                WriteBytesCore(deviceHandle, DebugModeSlaveAddress, DebugModeStatusCommand);
                Thread.Sleep(DebugModeReadWaitMs);

                lastRead = ReadBytesCore(deviceHandle, DebugModeSlaveAddress, 4);
                traceBuffer[traceIndex++] = $"T={waitedMs}ms:{FormatBytes(lastRead)}";
                if (lastRead.Length >= 3 && lastRead[2] == 0xC0)
                {
                    matched = true;
                    trace = TrimTrace(traceBuffer, traceIndex);
                    return lastRead;
                }
            }

            matched = false;
            trace = TrimTrace(traceBuffer, traceIndex);
            return lastRead;
        }

        private static void WriteBytesCore(int deviceHandle, int slaveAddr, byte[] data)
        {
            var result = UsbIicNative.IIC_WriteBytes(
                deviceHandle,
                DefaultIicIndex,
                checked((short)slaveAddr),
                data,
                data.Length,
                DefaultTimeoutMs);

            EnsureIicSuccess(result, "I2C write");
        }

        private static byte[] ReadBytesCore(int deviceHandle, int slaveAddr, int readLen)
        {
            var buffer = new byte[readLen];
            var result = UsbIicNative.IIC_ReadBytes(
                deviceHandle,
                DefaultIicIndex,
                checked((short)slaveAddr),
                buffer,
                readLen,
                DefaultTimeoutMs);

            EnsureIicSuccess(result, "I2C read");
            return buffer;
        }

        private static void EnsureIicSuccess(int result, string operation)
        {
            if (result != UsbIicNative.IicSuccess)
            {
                throw new InvalidOperationException($"{operation} failed: {result}");
            }
        }

        private static string FormatBytes(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return "<empty>";
            }

            return BitConverter.ToString(data).Replace("-", " ");
        }

        private static string[] TrimTrace(string[] source, int length)
        {
            var result = new string[length];
            Array.Copy(source, result, length);
            return result;
        }

        private static void EnsureNativeDllSearchPath()
        {
            if (Directory.Exists(VendorDllDirectory))
            {
                SetDllDirectory(VendorDllDirectory);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetDllDirectory(string lpPathName);
    }
}
