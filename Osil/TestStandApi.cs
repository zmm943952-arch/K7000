using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace Oscil
{
    public static class TestStandApi
    {
        private const string DefaultHost = "192.168.1.13";
        private const int DefaultPort = 5555;
        private const int DefaultTimeoutMs = 3000;
        private const double InvalidMeasurementValue = 9.9E+37;
        private const int DefaultVavgSampleCount = 3;
        private const double DefaultProbeRatio = 10.0;
        private const double DefaultTriggerLevelVolts = 0.0;
        private const int MeasurementRetryCount = 5;
        private const int MeasurementRetryDelayMs = 200;
        private const int TriggerStabilizationAttempts = 6;
        private const int TriggerSettleDelayMs = 150;
        private const double MinTimebaseScaleSeconds = 1E-7;
        private const double MaxTimebaseScaleSeconds = 5E-2;
        private const double TriggerLevelNudgeVolts = 0.5;
        private const int DefaultWaveformPointCount = 1200;
        private const int AutoScaleSettleDelayMs = 2500;
        private const int ScopeReadyRetryCount = 10;
        private const int ScopeReadyRetryDelayMs = 500;
        private const byte WaveformClipLowThreshold = 3;
        private const byte WaveformClipHighThreshold = 252;

        public static double ReadFrequency(int channel)
        {
            return ReadFrequency(DefaultHost, DefaultPort, channel, DefaultTimeoutMs);
        }

        public static double ReadDutyCycle(int channel)
        {
            return ReadDutyCycle(DefaultHost, DefaultPort, channel, DefaultTimeoutMs);
        }

        public static void ReadFrequencyAndDutyCycle(int channel, out double frequencyHz, out double dutyCyclePercent)
        {
            ReadFrequencyAndDutyCycle(DefaultHost, DefaultPort, channel, DefaultTimeoutMs, out frequencyHz, out dutyCyclePercent);
        }

        public static double ReadFrequency(string host, int port, int channel, int timeoutMs = DefaultTimeoutMs)
        {
            return ExecuteMeasurementWithRetry(() =>
            {
                using (var client = CreateClient(host, port, timeoutMs))
                {
                    client.Connect();
                    InitializeScope(client, channel);
                    return client.ReadFrequency(channel);
                }
            });
        }

        public static double ReadDutyCycle(string host, int port, int channel, int timeoutMs = DefaultTimeoutMs)
        {
            return ReadDutyCycleWithFallback(host, port, channel, timeoutMs);
        }

        public static void ReadFrequencyAndDutyCycle(string host, int port, int channel, int timeoutMs, out double frequencyHz, out double dutyCyclePercent)
        {
            frequencyHz = ReadFrequency(host, port, channel, timeoutMs);
            dutyCyclePercent = ReadDutyCycleWithFallback(host, port, channel, timeoutMs);
        }

        public static ScopeMeasurementResult ReadMeasurement(string host, int port, int channel, int timeoutMs = DefaultTimeoutMs)
        {
            return new ScopeMeasurementResult(
                ReadFrequency(host, port, channel, timeoutMs),
                ReadDutyCycleWithFallback(host, port, channel, timeoutMs));
        }

        public static ScopeMeasurementResult ReadMeasurement(int channel)
        {
            return ReadMeasurement(DefaultHost, DefaultPort, channel, DefaultTimeoutMs);
        }

        public static double ReadVavg(int channel)
        {
            return ReadVavg(DefaultHost, DefaultPort, channel, DefaultTimeoutMs);
        }

        public static double ReadVavg(string host, int port, int channel, int timeoutMs = DefaultTimeoutMs)
        {
            return ExecuteMeasurementWithRetry(() =>
            {
                using (var client = CreateClient(host, port, timeoutMs))
                {
                    client.Connect();
                    InitializeScope(client, channel);
                    var total = 0.0;
                    var validCount = 0;

                    for (var i = 0; i < DefaultVavgSampleCount; i++)
                    {
                        var value = client.QueryMeasurement("VAVG", channel);
                        if (IsInvalidMeasurementValue(value))
                        {
                            continue;
                        }

                        total += value;
                        validCount++;
                    }

                    if (validCount > 0)
                    {
                        return total / validCount / 10.0;
                    }
                }

                return ReadVavgFromWaveform(host, port, channel, timeoutMs);
            });
        }

        private static bool IsInvalidMeasurementValue(double value)
        {
            return Math.Abs(value - InvalidMeasurementValue) < 1E+30;
        }

        private static double ReadDutyCycleWithFallback(string host, int port, int channel, int timeoutMs)
        {
            return ExecuteMeasurementWithRetry(() =>
            {
                using (var client = CreateClient(host, port, timeoutMs))
                {
                    client.Connect();
                    InitializeScope(client, channel);
                    try
                    {
                        return client.ReadPositiveDutyCycle(channel);
                    }
                    catch (InvalidOperationException)
                    {
                        return client.QueryMeasurement("DUTY", channel);
                    }
                }
            });
        }

        private static void InitializeScope(ScopeMeasurementClient client, int channel)
        {
            client.SendCommand($":CHANnel{channel}:DISPlay ON");
            client.SendCommand($":CHANnel{channel}:COUPling DC");
            client.SendCommand($":CHANnel{channel}:PROBe {DefaultProbeRatio.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            AutoFitWaveform(client, channel);
            client.SendCommand(":TRIGger:MODE EDGE");
            client.SendCommand(":TRIGger:SWEep AUTO");
            client.SendCommand($":TRIGger:EDGE:SOURce CHANnel{channel}");
            client.SendCommand(":TRIGger:EDGE:SLOPe POSitive");
            StabilizeTrigger(client, channel);
        }

        private static void AutoFitWaveform(ScopeMeasurementClient client, int channel)
        {
            if (!ShouldAutoScale(client, channel))
            {
                return;
            }

            client.SendCommand(":AUToscale");
            Thread.Sleep(AutoScaleSettleDelayMs);
            WaitForScopeReady(client);
            client.SendCommand($":CHANnel{channel}:DISPlay ON");
            client.SendCommand($":CHANnel{channel}:COUPling DC");
            client.SendCommand($":CHANnel{channel}:PROBe {DefaultProbeRatio.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        }

        private static void WaitForScopeReady(ScopeMeasurementClient client)
        {
            for (var attempt = 0; attempt < ScopeReadyRetryCount; attempt++)
            {
                try
                {
                    var _ = client.QueryText(":TIMebase:SCALe?");
                    return;
                }
                catch (InvalidOperationException)
                {
                }
                catch (IOException)
                {
                }
                catch (SocketException)
                {
                }

                Thread.Sleep(ScopeReadyRetryDelayMs);
            }
        }

        private static bool ShouldAutoScale(ScopeMeasurementClient client, int channel)
        {
            if (HasInvalidVerticalMeasurements(client, channel))
            {
                return true;
            }

            try
            {
                var preamble = ReadWaveformPreamble(client, channel);
                var waveformBytes = ReadWaveformBytes(client, channel, preamble.Points);
                if (waveformBytes.Length == 0)
                {
                    return false;
                }

                var min = byte.MaxValue;
                var max = byte.MinValue;
                for (var i = 0; i < waveformBytes.Length; i++)
                {
                    var sample = waveformBytes[i];
                    if (sample < min)
                    {
                        min = sample;
                    }

                    if (sample > max)
                    {
                        max = sample;
                    }
                }

                return min <= WaveformClipLowThreshold || max >= WaveformClipHighThreshold;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static bool HasInvalidVerticalMeasurements(ScopeMeasurementClient client, int channel)
        {
            foreach (var item in new[] { "VAVG", "VMAX", "VMIN", "VTOP", "VBASE" })
            {
                try
                {
                    var value = client.QueryMeasurement(item, channel);
                    if (IsInvalidMeasurementValue(value))
                    {
                        return true;
                    }
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }

            return false;
        }

        private static void StabilizeTrigger(ScopeMeasurementClient client, int channel)
        {
            foreach (var slope in new[] { "POSitive", "NEGative" })
            {
                client.SendCommand($":TRIGger:EDGE:SLOPe {slope}");

                for (var attempt = 0; attempt < TriggerStabilizationAttempts; attempt++)
                {
                    TryConfigureTimebase(client, channel);

                    foreach (var triggerLevel in GetTriggerLevelCandidates(client, channel))
                    {
                        client.SendCommand($":TRIGger:EDGE:LEVel {triggerLevel.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                        Thread.Sleep(TriggerSettleDelayMs);

                        if (IsTriggerLocked(client))
                        {
                            return;
                        }
                    }
                }
            }

            client.SendCommand($":TRIGger:EDGE:LEVel {DefaultTriggerLevelVolts.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        }

        private static void TryConfigureTimebase(ScopeMeasurementClient client, int channel)
        {
            try
            {
                var frequencyHz = client.ReadFrequency(channel);
                if (IsInvalidMeasurementValue(frequencyHz) || frequencyHz <= 0.0)
                {
                    return;
                }

                var periodSeconds = 1.0 / frequencyHz;
                var scaleSeconds = Clamp(periodSeconds * 0.5, MinTimebaseScaleSeconds, MaxTimebaseScaleSeconds);
                client.SendCommand($":TIMebase:SCALe {scaleSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            }
            catch (InvalidOperationException)
            {
            }
        }

        private static IEnumerable<double> GetTriggerLevelCandidates(ScopeMeasurementClient client, int channel)
        {
            var candidates = new List<double>();

            try
            {
                var vTop = client.QueryMeasurement("VTOP", channel);
                var vBase = client.QueryMeasurement("VBASE", channel);

                if (!IsInvalidMeasurementValue(vTop) && !IsInvalidMeasurementValue(vBase))
                {
                    var midpoint = (vTop + vBase) / 2.0;
                    candidates.Add(midpoint);
                    candidates.Add(vBase + ((vTop - vBase) * 0.25));
                    candidates.Add(vBase + ((vTop - vBase) * 0.75));
                }
            }
            catch (InvalidOperationException)
            {
            }

            try
            {
                var vMax = client.QueryMeasurement("VMAX", channel);
                var vMin = client.QueryMeasurement("VMIN", channel);

                if (!IsInvalidMeasurementValue(vMax) && !IsInvalidMeasurementValue(vMin))
                {
                    var midpoint = (vMax + vMin) / 2.0;
                    candidates.Add(midpoint);
                    candidates.Add(vMin + ((vMax - vMin) * 0.25));
                    candidates.Add(vMin + ((vMax - vMin) * 0.75));
                }
            }
            catch (InvalidOperationException)
            {
            }

            foreach (var singleLevel in GetSingleEndedLevels(client, channel))
            {
                candidates.Add(singleLevel - TriggerLevelNudgeVolts);
                candidates.Add(singleLevel);
                candidates.Add(singleLevel + TriggerLevelNudgeVolts);
            }

            candidates.Add(DefaultTriggerLevelVolts);

            return DistinctCandidates(candidates);
        }

        private static bool IsTriggerLocked(ScopeMeasurementClient client)
        {
            try
            {
                var status = client.QueryText(":TRIGger:STATus?");
                return string.Equals(status, "TD", StringComparison.OrdinalIgnoreCase);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static IEnumerable<double> GetSingleEndedLevels(ScopeMeasurementClient client, int channel)
        {
            var levels = new List<double>();

            foreach (var item in new[] { "VBASE", "VMIN", "VTOP", "VMAX" })
            {
                try
                {
                    var value = client.QueryMeasurement(item, channel);
                    if (!IsInvalidMeasurementValue(value))
                    {
                        levels.Add(value);
                    }
                }
                catch (InvalidOperationException)
                {
                }
            }

            return levels;
        }

        private static IEnumerable<double> DistinctCandidates(IEnumerable<double> values)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in values)
            {
                var key = Math.Round(value, 3).ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
                if (seen.Add(key))
                {
                    yield return value;
                }
            }
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }

        private static ScopeMeasurementClient CreateClient(string host, int port, int timeoutMs)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                throw new ArgumentException("Host is required.", nameof(host));
            }

            return new ScopeMeasurementClient(host, port, timeoutMs);
        }

        private static double ReadVavgFromWaveform(string host, int port, int channel, int timeoutMs)
        {
            var preamble = ReadWaveformPreamble(host, port, channel, timeoutMs);
            var waveformBytes = ReadWaveformBytes(host, port, channel, timeoutMs, preamble.Points);

            if (waveformBytes.Length == 0)
            {
                throw new InvalidOperationException("Oscilloscope returned empty waveform data.");
            }

            var total = 0.0;
            for (var i = 0; i < waveformBytes.Length; i++)
            {
                total += ConvertWaveformByteToVoltage(waveformBytes[i], preamble);
            }

            return total / waveformBytes.Length / 10.0;
        }

        private static WaveformPreamble ReadWaveformPreamble(string host, int port, int channel, int timeoutMs)
        {
            using (var client = CreateClient(host, port, timeoutMs))
            {
                client.Connect();
                InitializeScope(client, channel);
                return ReadWaveformPreamble(client, channel);
            }
        }

        private static byte[] ReadWaveformBytes(string host, int port, int channel, int timeoutMs, int points)
        {
            using (var client = CreateClient(host, port, timeoutMs))
            {
                client.Connect();
                InitializeScope(client, channel);
                return ReadWaveformBytes(client, channel, points);
            }
        }

        private static WaveformPreamble ReadWaveformPreamble(ScopeMeasurementClient client, int channel)
        {
            ConfigureWaveformTransfer(client, channel, DefaultWaveformPointCount);
            var response = client.QueryText(":WAVeform:PREamble?");
            return WaveformPreamble.Parse(response);
        }

        private static byte[] ReadWaveformBytes(ScopeMeasurementClient client, int channel, int points)
        {
            ConfigureWaveformTransfer(client, channel, points);
            return client.QueryBinaryBlock(":WAVeform:DATA?");
        }

        private static void ConfigureWaveformTransfer(ScopeMeasurementClient client, int channel, int points)
        {
            client.SendCommand($":WAVeform:SOURce CHANnel{channel}");
            client.SendCommand(":WAVeform:MODE NORMal");
            client.SendCommand(":WAVeform:FORMat BYTE");
            client.SendCommand(":WAVeform:STARt 1");
            client.SendCommand($":WAVeform:STOP {points.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        }

        private static double ConvertWaveformByteToVoltage(byte sample, WaveformPreamble preamble)
        {
            return (sample - preamble.YOrigin - preamble.YReference) * preamble.YIncrement;
        }

        private static T ExecuteMeasurementWithRetry<T>(Func<T> action)
        {
            Exception? lastError = null;

            for (var attempt = 0; attempt < MeasurementRetryCount; attempt++)
            {
                try
                {
                    return action();
                }
                catch (Exception ex) when (IsTransientMeasurementException(ex) && attempt < MeasurementRetryCount - 1)
                {
                    lastError = ex;
                    Thread.Sleep(MeasurementRetryDelayMs);
                }
            }

            if (lastError != null)
            {
                throw lastError;
            }

            return action();
        }

        private static bool IsTransientMeasurementException(Exception ex)
        {
            return ex is InvalidOperationException
                || ex is IOException
                || ex is SocketException;
        }

        private sealed class WaveformPreamble
        {
            private WaveformPreamble(int points, double yIncrement, double yOrigin, double yReference)
            {
                Points = points;
                YIncrement = yIncrement;
                YOrigin = yOrigin;
                YReference = yReference;
            }

            public int Points { get; }

            public double YIncrement { get; }

            public double YOrigin { get; }

            public double YReference { get; }

            public static WaveformPreamble Parse(string response)
            {
                if (string.IsNullOrWhiteSpace(response))
                {
                    throw new InvalidOperationException("Empty waveform preamble response.");
                }

                var parts = response.Split(',');
                if (parts.Length < 10)
                {
                    throw new InvalidOperationException($"Invalid waveform preamble response: '{response}'.");
                }

                var points = ParseInt(parts[2], response);
                var yIncrement = ParseDouble(parts[7], response);
                var yOrigin = ParseDouble(parts[8], response);
                var yReference = ParseDouble(parts[9], response);
                return new WaveformPreamble(points, yIncrement, yOrigin, yReference);
            }

            private static int ParseInt(string text, string response)
            {
                if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value))
                {
                    throw new InvalidOperationException($"Invalid waveform preamble response: '{response}'.");
                }

                return value;
            }

            private static double ParseDouble(string text, string response)
            {
                if (!double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float | System.Globalization.NumberStyles.AllowThousands, System.Globalization.CultureInfo.InvariantCulture, out var value))
                {
                    throw new InvalidOperationException($"Invalid waveform preamble response: '{response}'.");
                }

                return value;
            }
        }
    }
}
