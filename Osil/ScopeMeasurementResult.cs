namespace Oscil
{
    public sealed class ScopeMeasurementResult
    {
        public ScopeMeasurementResult(double frequencyHz, double dutyCyclePercent)
        {
            FrequencyHz = frequencyHz;
            DutyCyclePercent = dutyCyclePercent;
        }

        public double FrequencyHz { get; }

        public double DutyCyclePercent { get; }
    }
}
