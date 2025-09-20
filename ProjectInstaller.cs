// ProjectInstaller.cs
using System.ComponentModel;
using System.ServiceProcess;

namespace LocateMousePointer
{
    [RunInstaller(true)]
    public class ProjectInstaller : System.Configuration.Install.Installer
    {
        private ServiceProcessInstaller processInstaller;
        private ServiceInstaller serviceInstaller;

        public ProjectInstaller()
        {
            processInstaller = new ServiceProcessInstaller
            {
                Account = ServiceAccount.LocalSystem
            };

            serviceInstaller = new ServiceInstaller
            {
                ServiceName = MyMouseScalerService.ServiceNameConst,
                DisplayName = "Mouse Scaler Service",
                Description = "Detects mouse shake and (when run in interactive session) enlarges cursor smoothly.",
                StartType = ServiceStartMode.Automatic
            };

            Installers.Add(processInstaller);
            Installers.Add(serviceInstaller);
        }
    }
}
