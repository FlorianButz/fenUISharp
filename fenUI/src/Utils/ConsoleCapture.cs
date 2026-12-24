using System.Text;

namespace FenUISharp
{
    internal static class ConsoleCapture
    {
        // Bounded, otherwise a long running app would keep every line it ever logged in memory
        private const int MaxLogLength = 256 * 1024;
        private static BoundedLogWriter logWriter = new BoundedLogWriter();
        private static TextWriter originalConsoleOut = Console.Out;

        public static void StartCapture()
        {
            var multiWriter = new MultiWriter(originalConsoleOut, logWriter);
            Console.SetOut(multiWriter);
            Console.SetError(Console.Out);
        }

        public static string GetLog() => logWriter.ToString();

        public static void SaveErrorLogToFile(string path)
        {
            string text = $"======== fenUI ERROR LOG: {DateTime.Now.ToLongDateString()}, {DateTime.Now.ToLongTimeString()} ========" + "\r\n\r\n" + logWriter.ToString();
            File.WriteAllText(path, text);
        }

        private class BoundedLogWriter : TextWriter
        {
            private readonly StringBuilder _log = new();

            public override Encoding Encoding => Encoding.UTF8;

            public override void Write(char value) { lock (_log) { _log.Append(value); Trim(); } }
            public override void Write(string? value) { lock (_log) { _log.Append(value); Trim(); } }
            public override void WriteLine(string? value) { lock (_log) { _log.Append(value).AppendLine(); Trim(); } }
            public override string ToString() { lock (_log) return _log.ToString(); }

            private void Trim()
            {
                // Drop half at once so trimming stays rare
                if (_log.Length > MaxLogLength) _log.Remove(0, _log.Length - MaxLogLength / 2);
            }
        }

        private class MultiWriter : TextWriter
        {
            private readonly TextWriter[] writers;
            public MultiWriter(params TextWriter[] writers) => this.writers = writers;

            public override Encoding Encoding => Encoding.UTF8;
            public override void Write(char value)
            {
                foreach (var w in writers) w.Write(value);
            }
            public override void Write(string value)
            {
                foreach (var w in writers) w.Write(value);
            }
            public override void WriteLine(string value)
            {
                foreach (var w in writers) w.WriteLine(value);
            }
        }
    }

}