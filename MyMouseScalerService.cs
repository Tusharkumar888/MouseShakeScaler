// MyMouseScalerService.cs
using System;
using System.Diagnostics;
using System.ServiceProcess;
using System.Threading;

namespace LocateMousePointer
{
    public class MyMouseScalerService : ServiceBase
    {
        public const string ServiceNameConst = "MouseScalerService";
        private MouseScaler _scaler;

        public MyMouseScalerService()
        {
            ServiceName = ServiceNameConst;
            CanStop = true;
            CanPauseAndContinue = false;
            AutoLog = true;
        }

        protected override void OnStart(string[] args)
        {
            // Start scaler in service mode (note: as service this won't affect interactive session cursor)
            _scaler = new MouseScaler(null); // null -> use system arrow
            ThreadPool.QueueUserWorkItem(_ => {
                try { _scaler.Start(); }
                catch (Exception ex) { EventLog.WriteEntry(ServiceName, "Start error: " + ex.Message, EventLogEntryType.Error); }
            });
            EventLog.WriteEntry(ServiceName, "MouseScalerService started.", EventLogEntryType.Information);
        }

        protected override void OnStop()
        {
            try
            {
                _scaler?.Stop();
                _scaler?.Dispose();
                _scaler = null;
            }
            catch (Exception ex)
            {
                EventLog.WriteEntry(ServiceName, "Stop error: " + ex.Message, EventLogEntryType.Error);
            }
            EventLog.WriteEntry(ServiceName, "MouseScalerService stopped.", EventLogEntryType.Information);
        }

        // Convenience method for running as console (for debugging or user-mode run)
        public void RunAsConsole()
        {
            _scaler = new MouseScaler(null);
            _scaler.Start();
            Console.WriteLine("Running in console mode. Press Enter to stop.");
            Console.ReadLine();
            _scaler.Stop();
            _scaler.Dispose();
        }
    }
}
