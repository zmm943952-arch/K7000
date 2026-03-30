namespace SG
{
    public static class TestStandApi
    {
        private const int DefaultTimeoutMs = 3000;
        private const int DefaultOutputChannel = 1;
        private const int DefaultBaudRate = 115200;
        private const double EncApFrequencyHz = 2.5;
        private const double EncApHighLevelVolts = 3.3;
        private const double EncApLowLevelVolts = 0.0;
        private const double EncApDutyPercent = 50.0;
        private const double EncAp1PhaseDegrees = 90.0;
        private const double EncAp2PhaseDegrees = 180.0;

        public static string GetIdentity(string comPort)
        {
            return GetIdentity(comPort, DefaultTimeoutMs, DefaultBaudRate);
        }

        public static string GetIdentity(string resourceName, int timeoutMs = DefaultTimeoutMs, int baudRate = DefaultBaudRate)
        {
            using (var client = new Afg2225Client(resourceName, timeoutMs, baudRate))
            {
                client.Connect();
                return client.GetIdentity();
            }
        }

        public static void RecallMemory(string comPort, int slot)
        {
            using (var client = new Afg2225Client(comPort, DefaultTimeoutMs, DefaultBaudRate))
            {
                client.Connect();
                client.RecallState(slot);
            }
        }

        public static void RecallMemoryAndOutput(string comPort, int slot)
        {
            RecallMemoryAndOutput(comPort, slot, DefaultOutputChannel);
        }

        public static void RecallMemoryAndOutput(string comPort, int slot, int outputChannel)
        {
            using (var client = new Afg2225Client(comPort, DefaultTimeoutMs, DefaultBaudRate))
            {
                client.Connect();
                client.RecallState(slot);
                client.OutputOn(outputChannel);
            }
        }

        public static void SetOutput(string comPort, int channel, bool enabled)
        {
            using (var client = new Afg2225Client(comPort, DefaultTimeoutMs, DefaultBaudRate))
            {
                client.Connect();
                if (enabled)
                {
                    client.OutputOn(channel);
                }
                else
                {
                    client.OutputOff(channel);
                }
            }
        }

        public static void ConfigureEncApWaveform(string comPort)
        {
            using (var client = new Afg2225Client(comPort, DefaultTimeoutMs, DefaultBaudRate))
            {
                client.Connect();
                client.ConfigureSquareWave(1, EncApFrequencyHz, EncApHighLevelVolts, EncApLowLevelVolts, EncApDutyPercent, EncAp1PhaseDegrees);
                client.ConfigureSquareWave(2, EncApFrequencyHz, EncApHighLevelVolts, EncApLowLevelVolts, EncApDutyPercent, EncAp2PhaseDegrees);
                client.OutputOn(1);
                client.OutputOn(2);
            }
        }
    }
}
