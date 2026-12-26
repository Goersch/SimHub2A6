using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace SimHub2SimRig.Accelerometer
{
    // Disk I/O never runs on the serial reader or UI thread. A full bounded
    // queue ends acquisition explicitly rather than silently losing log rows.
    public sealed class CsvLog : IDisposable
    {
        sealed class LogBlock
        {
            public SampleBlock Block;
            public PositionSample Position;
        }
        readonly BlockingCollection<LogBlock> queue = new BlockingCollection<LogBlock>(256);
        readonly Thread worker;
        readonly StreamWriter writer;
        StreamWriter positionsWriter;
        Exception failure;
        public readonly string FilePath;
        public string PositionsFilePath { get { return Path.ChangeExtension(FilePath, ".positions.csv"); } }
        public Exception Failure { get { return Interlocked.CompareExchange(ref failure, null, null); } }
        public CsvLog(string root)
        {
            string directory = Path.Combine(root, "LOG", "Accelerometer"); Directory.CreateDirectory(directory);
            string stem = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            FileStream file = null; int suffix = 0;
            while (file == null)
            {
                FilePath = Path.Combine(directory, stem + (suffix == 0 ? "" : "_" + suffix.ToString("00", CultureInfo.InvariantCulture)) + ".csv");
                try { file = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read); }
                catch (IOException) { if (!File.Exists(FilePath)) throw; suffix++; }
            }
            writer = new StreamWriter(file, new UTF8Encoding(true)) { NewLine = "\n" };
            try
            {
                writer.WriteLine("Timestamp;TimestampUtc;EspMicroseconds;SampleIndex;BootId;Sensor;X_m_s2;Y_m_s2;Z_m_s2;ClockSynchronized;FifoOverrun;TimestampEstimated;DroppedSamples;BlockSequence;X_filtered_m_s2;Y_filtered_m_s2;Z_filtered_m_s2;X_angle_deg;Y_angle_deg;Z_angle_deg");
                writer.Flush();
            }
            catch { writer.Dispose(); throw; }
            worker = new Thread(WriteLoop) { IsBackground = true, Name = "AccelerometerCsv" }; worker.Start();
        }
        public void Add(SampleBlock block)
        {
            if (Failure != null) throw new AcquisitionException("log_write_failed", Failure);
            if (!queue.TryAdd(new LogBlock { Block = block })) throw new AcquisitionException("log_backlog");
        }
        static string Number(float value) { return value.ToString("R", CultureInfo.InvariantCulture); }
        public void AddPositions(PositionSample sample)
        {
            if (Failure != null) throw new AcquisitionException("log_write_failed", Failure);
            if (!queue.TryAdd(new LogBlock { Position = sample })) throw new AcquisitionException("log_backlog");
        }
        static string FilteredNumber(Sample sample, int axis) { return sample.FilteredValues[axis].ToString("R", CultureInfo.InvariantCulture); }
        void WriteLoop()
        {
            long flushed = ClockSync.MonotonicUs;
            try
            {
                while (!queue.IsCompleted)
                {
                    LogBlock entry;
                    if (queue.TryTake(out entry, 100)) {
                        if (entry.Position != null) WritePositions(entry.Position);
                        SampleBlock block = entry.Block;
                        if (block != null)
                        foreach (Sample sample in block.Samples)
                        {
                            DateTime utc = sample.Synchronized ? ClockSync.Epoch.AddTicks(checked(sample.UtcUs * 10)) : ClockSync.Epoch;
                            string stamp = sample.Synchronized ? utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture) : "";
                            string utcStamp = sample.Synchronized ? utc.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture) : "";
                            writer.WriteLine(string.Join(";", new[] { stamp, utcStamp, sample.EspUs.ToString(CultureInfo.InvariantCulture), sample.Index.ToString(CultureInfo.InvariantCulture), block.BootId.ToString("X8", CultureInfo.InvariantCulture), SensorCode(sample.Sensor), Number(sample.Values[0]), Number(sample.Values[1]), Number(sample.Values[2]), sample.Synchronized ? "1" : "0", (sample.Flags & 2) != 0 ? "1" : "0", (sample.Flags & 4) != 0 ? "1" : "0", block.Dropped.ToString(CultureInfo.InvariantCulture), block.PacketSequence.ToString(CultureInfo.InvariantCulture), FilteredNumber(sample, 0), FilteredNumber(sample, 1), FilteredNumber(sample, 2), Number(sample.Angles[0]), Number(sample.Angles[1]), Number(sample.Angles[2]) }));
                        }
                    }
                    long now = ClockSync.MonotonicUs;
                    if (now - flushed >= 1000000) { writer.Flush(); if (positionsWriter != null) positionsWriter.Flush(); flushed = now; }
                }
            }
            catch (Exception error) { Interlocked.Exchange(ref failure, error); }
            finally
            {
                try { writer.Dispose(); }
                catch (Exception error) { Interlocked.Exchange(ref failure, error); }
                try { if (positionsWriter != null) positionsWriter.Dispose(); }
                catch (Exception error) { Interlocked.Exchange(ref failure, error); }
            }
        }
        void WritePositions(PositionSample sample)
        {
            if (positionsWriter == null) {
                positionsWriter = new StreamWriter(new FileStream(PositionsFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true)) { NewLine = "\n" };
                positionsWriter.WriteLine("TimestampUtc;MonotonicMicroseconds;" + string.Join(";", Enumerable.Range(1, 7).Select(a => "TargetPosition" + a)));
            }
            string stamp = ClockSync.Epoch.AddTicks(checked(sample.UtcUs * 10)).ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);
            positionsWriter.WriteLine(stamp + ";" + sample.MonotonicUs.ToString(CultureInfo.InvariantCulture) + ";" + string.Join(";", sample.Target.Select(v => v.ToString("R", CultureInfo.InvariantCulture))));
        }
        public static string SensorCode(int sensor) { return new[] { "VL", "VR", "HR", "HL" }[sensor]; }
        public void Dispose()
        {
            queue.CompleteAdding();
            if (!worker.Join(5000)) throw new AcquisitionException("log_shutdown_timeout");
            if (Failure != null) throw new AcquisitionException("log_write_failed", Failure);
            queue.Dispose();
        }
    }
}
