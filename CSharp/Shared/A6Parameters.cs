using System.Collections.Generic;

namespace SimHub2SimRig.Shared
{
    public sealed class A6ParameterValue
    {
        public int Address { get; set; }
        public long Value { get; set; }
        public bool Is32Bit { get; set; }
    }

    public sealed class A6SetupData
    {
        public int MaxDrives { get; set; }
        public int ParameterCount { get; set; }
        public Dictionary<string, A6SetupParameter> Parameters { get; set; }
    }

    public sealed class A6SetupParameter
    {
        public A6SetupParameter() { Factor = 1; }
        // Display metadata used only by the HMI; register values stay unscaled.
        public int Factor { get; set; }
        public bool ReadOnly { get; set; }
        public string Name { get; set; }
        public long ValueRangeFrom { get; set; }
        public long ValueRangeTo { get; set; }
        public long Default { get; set; }
        public string Unit { get; set; }
        public string DataType { get; set; }
        public Dictionary<string, long> ActualValues { get; set; }
        public Dictionary<string, A6ParameterReadError> ReadErrors { get; set; }
    }

    public sealed class A6ParameterReadError
    {
        public int ExceptionCode { get; set; }
        public string Detail { get; set; }
        public string AttemptedAtUtc { get; set; }
    }
}
