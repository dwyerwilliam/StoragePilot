using System.ComponentModel;
using System.ServiceProcess;

namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>Real service control through System.ServiceProcess (TECHNICAL_SPEC 15.6.4). Tests never call it.
/// Each call returns false on failure and logs the reason; it never throws for a service that cannot be changed.</summary>
public sealed class ServiceControl : IServiceControl
{
    /// <summary>ERROR_SERVICE_DOES_NOT_EXIST.</summary>
    private const int ServiceDoesNotExist = 1060;

    private readonly Serilog.ILogger _log;

    public ServiceControl(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public ServiceState GetState(string serviceName)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceName);
        try
        {
            using var controller = new ServiceController(serviceName);
            return controller.Status switch
            {
                ServiceControllerStatus.Stopped => ServiceState.Stopped,
                ServiceControllerStatus.Running => ServiceState.Running,
                _ => ServiceState.Other,
            };
        }
        catch (InvalidOperationException ex) when (ex.InnerException is Win32Exception { NativeErrorCode: ServiceDoesNotExist })
        {
            return ServiceState.NotFound;
        }
    }

    public bool Stop(string serviceName, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceName);
        try
        {
            using var controller = new ServiceController(serviceName);
            if (controller.Status == ServiceControllerStatus.Stopped)
            {
                return true;
            }

            controller.Stop();
            controller.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or System.ServiceProcess.TimeoutException)
        {
            _log.Warning(ex, "Could not stop the service {Service}.", serviceName);
            return false;
        }
    }

    public bool Start(string serviceName, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceName);
        try
        {
            using var controller = new ServiceController(serviceName);
            if (controller.Status == ServiceControllerStatus.Running)
            {
                return true;
            }

            controller.Start();
            controller.WaitForStatus(ServiceControllerStatus.Running, timeout);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or System.ServiceProcess.TimeoutException)
        {
            _log.Warning(ex, "Could not start the service {Service}.", serviceName);
            return false;
        }
    }
}
