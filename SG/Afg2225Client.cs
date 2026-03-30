using System;
using System.IO.Ports;
using System.Threading;

namespace SG
{
    public sealed class Afg2225Client : IDisposable
    {
        private const int DefaultBaudRate = 115200;
        private readonly string _portName;
        private readonly int _timeoutMs;
        private readonly int _baudRate;
        private SerialPort? _serialPort;
        private bool _disposed;

        public Afg2225Client(string portName, int timeoutMs = 3000, int baudRate = DefaultBaudRate)
        {
            if (string.IsNullOrWhiteSpace(portName))
            {
                throw new ArgumentException("Port name is required.", nameof(portName));
            }

            if (timeoutMs <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(timeoutMs), "Timeout must be greater than 0.");
            }

            if (baudRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(baudRate), "Baud rate must be greater than 0.");
            }

            _portName = portName;
            _timeoutMs = timeoutMs;
            _baudRate = baudRate;
        }

        public void Connect()
        {
            ThrowIfDisposed();

            if (_serialPort != null)
            {
                return;
            }

            var serialPort = new SerialPort(_portName, _baudRate, Parity.None, 8, StopBits.One)
            {
                Handshake = Handshake.None,
                ReadTimeout = _timeoutMs,
                WriteTimeout = _timeoutMs,
                NewLine = "\n"
            };

            serialPort.Open();
            serialPort.DiscardInBuffer();
            serialPort.DiscardOutBuffer();
            _serialPort = serialPort;
        }

        public string Query(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                throw new ArgumentException("Command is required.", nameof(command));
            }

            EnsureConnected();
            _serialPort!.WriteLine(command);
            return _serialPort.ReadLine().Trim();
        }

        public void SendCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                throw new ArgumentException("Command is required.", nameof(command));
            }

            EnsureConnected();
            _serialPort!.WriteLine(command);
        }

        public string GetIdentity()
        {
            return Query("*IDN?");
        }

        public void RecallState(int slot)
        {
            ValidateSlot(slot);
            SendCommand($"*RCL {slot}");
            Thread.Sleep(200);
        }

        public void OutputOn(int channel = 1)
        {
            ValidateChannel(channel);
            SendCommand($"OUTP{channel} ON");
        }

        public void OutputOff(int channel = 1)
        {
            ValidateChannel(channel);
            SendCommand($"OUTP{channel} OFF");
        }

        public void ConfigureSquareWave(int channel, double frequencyHz, double highLevelVolts, double lowLevelVolts, double dutyCyclePercent, double phaseDegrees)
        {
            ValidateChannel(channel);

            if (frequencyHz <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(frequencyHz), "Frequency must be greater than 0.");
            }

            if (dutyCyclePercent <= 0 || dutyCyclePercent >= 100)
            {
                throw new ArgumentOutOfRangeException(nameof(dutyCyclePercent), "Duty cycle must be between 0 and 100.");
            }

            var amplitudeVolts = highLevelVolts - lowLevelVolts;
            var offsetVolts = (highLevelVolts + lowLevelVolts) / 2.0;

            if (amplitudeVolts <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(highLevelVolts), "High level must be greater than low level.");
            }

            SendCommand($"SOUR{channel}:APPL:SQU {frequencyHz:0.###############},{amplitudeVolts:0.###############},{offsetVolts:0.###############}");
            SendCommand($"SOUR{channel}:SQU:DCYC {dutyCyclePercent:0.###############}");
            SendCommand($"SOUR{channel}:PHAS {phaseDegrees:0.###############}");
            Thread.Sleep(100);
        }

        private void EnsureConnected()
        {
            if (_serialPort == null)
            {
                Connect();
            }
        }

        private static void ValidateSlot(int slot)
        {
            if (slot < 0 || slot > 9)
            {
                throw new ArgumentOutOfRangeException(nameof(slot), "Slot must be between 0 and 9.");
            }
        }

        private static void ValidateChannel(int channel)
        {
            if (channel < 1 || channel > 2)
            {
                throw new ArgumentOutOfRangeException(nameof(channel), "Channel must be 1 or 2.");
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(Afg2225Client));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                if (_serialPort?.IsOpen == true)
                {
                    _serialPort.Close();
                }
            }
            catch
            {
            }

            try
            {
                _serialPort?.Dispose();
            }
            catch
            {
            }

            _serialPort = null;
        }
    }
}
