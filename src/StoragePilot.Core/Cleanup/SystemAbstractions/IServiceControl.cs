namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>The state of a Windows service as the executor needs it (TECHNICAL_SPEC 15.6.4).</summary>
public enum ServiceState { NotFound, Stopped, Running, Other }

/// <summary>Stops and starts the Windows services the WindowsUpdateCache executor pauses (TECHNICAL_SPEC 15.6.4).</summary>
public interface IServiceControl
{
    ServiceState GetState(string serviceName);
    bool Stop(string serviceName, TimeSpan timeout);
    bool Start(string serviceName, TimeSpan timeout);
}
