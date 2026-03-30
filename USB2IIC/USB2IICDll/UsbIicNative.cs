using System;
using System.Runtime.InteropServices;

namespace USB2IICDll
{
    internal static class UsbIicNative
    {
        internal const int IicSuccess = 0;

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
        internal static extern int IIC_Init(int deviceIndex, int iicIndex, ref IicConfig config);

        [DllImport("USB2XXX.dll")]
        internal static extern int IIC_GetSlaveAddr(int deviceIndex, int iicIndex, short[] slaveAddressBuffer);

        [DllImport("USB2XXX.dll")]
        internal static extern int IIC_WriteBytes(int deviceIndex, int iicIndex, short slaveAddr, byte[] writeData, int writeLen, int timeoutMs);

        [DllImport("USB2XXX.dll")]
        internal static extern int IIC_ReadBytes(int deviceIndex, int iicIndex, short slaveAddr, byte[] readData, int readLen, int timeoutMs);

        [DllImport("USB2XXX.dll")]
        internal static extern int IIC_WriteReadBytes(int deviceIndex, int iicIndex, short slaveAddr, byte[] writeData, int writeLen, byte[] readData, int readLen, int timeoutMs);
    }
}
