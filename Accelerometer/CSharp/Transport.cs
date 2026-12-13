using System;
using System.IO.Ports;

namespace SimHub2SimRig.Accelerometer
{
    public interface ITransport : IDisposable
    {
        bool IsOpen { get; }
        void Open();
        int Read(byte[] buffer, int offset, int count);
        void Write(byte[] buffer, int offset, int count);
        void Close();
    }
    public sealed class SerialTransport : ITransport
    {
        readonly SerialPort port;
        public SerialTransport(string name, int baud)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new AcquisitionException("select_port");
            port = new SerialPort(name, baud) { ReadTimeout = 100, WriteTimeout = 1000, ReadBufferSize = 65536, DtrEnable = false, RtsEnable = false };
        }
        public bool IsOpen { get { return port.IsOpen; } }
        public void Open() { port.Open(); }
        public int Read(byte[] buffer, int offset, int count) { return port.Read(buffer, offset, count); }
        public void Write(byte[] buffer, int offset, int count) { port.Write(buffer, offset, count); }
        public void Close() { port.Close(); }
        public void Dispose() { port.Dispose(); }
    }
}
