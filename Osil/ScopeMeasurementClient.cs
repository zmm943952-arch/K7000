using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Oscil
{
    public sealed class ScopeMeasurementClient : IDisposable
    {
        private const int MeasurementRetryCount = 3;
        private const int RetryDelayMs = 150;
        private readonly string _host;
        private readonly int _port;
        private readonly int _timeoutMs;
        private TcpClient? _tcpClient;
        private NetworkStream? _stream;
        private StreamReader? _reader;
        private StreamWriter? _writer;
        private bool _disposed;

        public ScopeMeasurementClient(string host, int port, int timeoutMs)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                throw new ArgumentException("Host is required.", nameof(host));
            }

            if (port <= 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
            }

            if (timeoutMs <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(timeoutMs), "Timeout must be greater than 0.");
            }

            _host = host;
            _port = port;
            _timeoutMs = timeoutMs;
        }

        public void Connect()
        {
            ThrowIfDisposed();

            if (_tcpClient != null)
            {
                return;
            }

            var client = new TcpClient
            {
                ReceiveTimeout = _timeoutMs,
                SendTimeout = _timeoutMs
            };

            client.Connect(_host, _port);

            var stream = client.GetStream();
            stream.ReadTimeout = _timeoutMs;
            stream.WriteTimeout = _timeoutMs;

            _tcpClient = client;
            _stream = stream;
            _reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
            _writer = new StreamWriter(stream, Encoding.ASCII, 1024, true)
            {
                NewLine = "\n",
                AutoFlush = true
            };
        }

        public double ReadFrequency(int channel)
        {
            return QueryMeasurementWithRetry("FREQuency", channel);
        }

        public double ReadPositiveDutyCycle(int channel)
        {
            try
            {
                return QueryMeasurementWithRetry("PDUTy", channel);
            }
            catch (InvalidOperationException ex) when (ShouldRetryMeasurement(ex))
            {
                ReconnectForRetry();
                return QueryMeasurementWithRetry("DUTY", channel);
            }
        }

        public ScopeMeasurementResult ReadFrequencyAndDutyCycle(int channel)
        {
            return new ScopeMeasurementResult(
                ReadFrequency(channel),
                ReadPositiveDutyCycle(channel));
        }

        public double QueryMeasurement(string measurementItem, int channel)
        {
            ValidateChannel(channel);

            if (string.IsNullOrWhiteSpace(measurementItem))
            {
                throw new ArgumentException("Measurement item is required.", nameof(measurementItem));
            }

            EnsureConnected();
            DrainPendingData();

            var command = $":MEASure:ITEM? {measurementItem},CHANnel{channel}";
            _writer!.WriteLine(command);

            var response = _reader!.ReadLine();
            if (string.IsNullOrWhiteSpace(response))
            {
                throw new InvalidOperationException($"Empty response from oscilloscope for command '{command}'.");
            }

            if (!double.TryParse(response.Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var value))
            {
                throw new InvalidOperationException($"Invalid numeric response from oscilloscope: '{response}'.");
            }

            return value;
        }

        public string QueryText(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                throw new ArgumentException("Command is required.", nameof(command));
            }

            EnsureConnected();
            DrainPendingData();

            _writer!.WriteLine(command);
            var response = _reader!.ReadLine();
            if (string.IsNullOrWhiteSpace(response))
            {
                throw new InvalidOperationException($"Empty response from oscilloscope for command '{command}'.");
            }

            return response.Trim();
        }

        public double QueryDouble(string command)
        {
            var response = QueryText(command);
            if (!double.TryParse(response, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var value))
            {
                throw new InvalidOperationException($"Invalid numeric response from oscilloscope: '{response}'.");
            }

            return value;
        }

        public byte[] QueryBinaryBlock(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                throw new ArgumentException("Command is required.", nameof(command));
            }

            EnsureConnected();
            DrainPendingData();

            _writer!.WriteLine(command);

            var firstByte = _stream!.ReadByte();
            if (firstByte < 0)
            {
                throw new InvalidOperationException($"Empty response from oscilloscope for command '{command}'.");
            }

            if (firstByte != '#')
            {
                throw new InvalidOperationException($"Invalid binary block response from oscilloscope for command '{command}'.");
            }

            var digitsByte = _stream.ReadByte();
            if (digitsByte < 0 || digitsByte < '0' || digitsByte > '9')
            {
                throw new InvalidOperationException($"Invalid binary block header from oscilloscope for command '{command}'.");
            }

            var lengthDigits = digitsByte - '0';
            var lengthBuffer = ReadExact(lengthDigits);
            var lengthText = Encoding.ASCII.GetString(lengthBuffer);
            if (!int.TryParse(lengthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var payloadLength) || payloadLength < 0)
            {
                throw new InvalidOperationException($"Invalid binary block length from oscilloscope for command '{command}'.");
            }

            var payload = ReadExact(payloadLength);
            DrainBinaryTerminator();
            return payload;
        }

        private double QueryMeasurementWithRetry(string measurementItem, int channel)
        {
            InvalidOperationException? lastError = null;

            for (var attempt = 0; attempt < MeasurementRetryCount; attempt++)
            {
                try
                {
                    return QueryMeasurement(measurementItem, channel);
                }
                catch (InvalidOperationException ex) when (ShouldRetryMeasurement(ex) && attempt < MeasurementRetryCount - 1)
                {
                    lastError = ex;
                    Thread.Sleep(RetryDelayMs);
                    ReconnectForRetry();
                }
            }

            if (lastError != null)
            {
                throw lastError;
            }

            return QueryMeasurement(measurementItem, channel);
        }

        public void SendCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                throw new ArgumentException("Command is required.", nameof(command));
            }

            EnsureConnected();
            DrainPendingData();
            _writer!.WriteLine(command);
        }

        private void EnsureConnected()
        {
            if (_tcpClient == null)
            {
                Connect();
            }
        }

        private void DrainPendingData()
        {
            if (_stream == null || !_stream.DataAvailable)
            {
                return;
            }

            var buffer = new byte[256];
            while (_stream.DataAvailable)
            {
                var _ = _stream.Read(buffer, 0, buffer.Length);
            }
        }

        private byte[] ReadExact(int count)
        {
            var buffer = new byte[count];
            var offset = 0;

            while (offset < count)
            {
                var read = _stream!.Read(buffer, offset, count - offset);
                if (read <= 0)
                {
                    throw new InvalidOperationException("Unexpected end of stream while reading waveform data.");
                }

                offset += read;
            }

            return buffer;
        }

        private void DrainBinaryTerminator()
        {
            if (_stream == null)
            {
                return;
            }

            while (_stream.DataAvailable)
            {
                var value = _stream.ReadByte();
                if (value < 0 || value == '\n')
                {
                    break;
                }
            }
        }

        private static void ValidateChannel(int channel)
        {
            if (channel < 1 || channel > 4)
            {
                throw new ArgumentOutOfRangeException(nameof(channel), "Channel must be between 1 and 4.");
            }
        }

        private static bool ShouldRetryMeasurement(InvalidOperationException ex)
        {
            return ex.Message.IndexOf("measure error!", StringComparison.OrdinalIgnoreCase) >= 0
                || ex.Message.IndexOf("Empty response", StringComparison.OrdinalIgnoreCase) >= 0
                || ex.Message.IndexOf("Command error", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ReconnectForRetry()
        {
            try
            {
                _writer?.Dispose();
            }
            catch
            {
            }

            try
            {
                _reader?.Dispose();
            }
            catch
            {
            }

            try
            {
                _stream?.Dispose();
            }
            catch
            {
            }

            try
            {
                _tcpClient?.Close();
            }
            catch
            {
            }

            _writer = null;
            _reader = null;
            _stream = null;
            _tcpClient = null;

            Connect();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ScopeMeasurementClient));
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
                _writer?.Dispose();
            }
            catch
            {
            }

            try
            {
                _reader?.Dispose();
            }
            catch
            {
            }

            try
            {
                _stream?.Dispose();
            }
            catch
            {
            }

            try
            {
                _tcpClient?.Close();
            }
            catch
            {
            }

            _writer = null;
            _reader = null;
            _stream = null;
            _tcpClient = null;
        }
    }
}
