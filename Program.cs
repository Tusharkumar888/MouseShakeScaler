// Program.cs
using System;
using System.ServiceProcess;

namespace LocateMousePointer
{
    static class Program
    {
        static void Main(string[] args)
        {
            // If run interactively (double-click / scheduled task at logon), run as console for easy testing.
            if (Environment.UserInteractive)
            {
                Console.WriteLine("Starting MouseScaler in interactive mode (for debugging/user-run).");
                var svc = new MyMouseScalerService();
                svc.RunAsConsole();
                return;
            }
            else
            {
                // Run as a proper Windows Service
                ServiceBase[] ServicesToRun;
                ServicesToRun = new ServiceBase[] { new MyMouseScalerService() };
                ServiceBase.Run(ServicesToRun);
            }
        }
    }
}
