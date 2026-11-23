using System.Collections;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace StoragePilot.Core.Cleanup.SystemAbstractions;

/// <summary>Reads the ConfigMgr client cache through the UIResourceMgr COM object (§15.6.3).
/// This is the ONLY file allowed to use dynamic. Every COM call runs on one STA thread.</summary>
public sealed class ConfigMgrCacheClient : IConfigMgrCacheClient
{
    private const string ProgId = "UIResource.UIResourceMgr";

    private readonly Serilog.ILogger _log;

    public ConfigMgrCacheClient(Serilog.ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public bool IsAvailable() => Type.GetTypeFromProgID(ProgId) is not null;

    public IReadOnlyList<ConfigMgrCacheElement> GetElements() => RunOnSta(GetElementsCore);

    /// <summary>Deletes one element through the client API (15.6.3). Never a folder inside ccmcache, and never the force flag.</summary>
    public void DeleteElement(string cacheElementId)
    {
        ArgumentException.ThrowIfNullOrEmpty(cacheElementId);
        RunOnSta(() =>
        {
            DeleteElementCore(cacheElementId);
            return 0;
        });
    }

    private static void DeleteElementCore(string cacheElementId)
    {
        Type? type = Type.GetTypeFromProgID(ProgId)
            ?? throw new InvalidOperationException("The ConfigMgr client isn't installed.");

        dynamic? manager = null;
        dynamic? cacheInfo = null;
        try
        {
            manager = Activator.CreateInstance(type);
            cacheInfo = manager!.GetCacheInfo();
            cacheInfo!.DeleteCacheElement(cacheElementId);
        }
        finally
        {
            if (cacheInfo is not null)
            {
                Marshal.FinalReleaseComObject((object)cacheInfo);
            }

            if (manager is not null)
            {
                Marshal.FinalReleaseComObject((object)manager);
            }
        }
    }

    private IReadOnlyList<ConfigMgrCacheElement> GetElementsCore()
    {
        Type? type = Type.GetTypeFromProgID(ProgId);
        if (type is null)
        {
            return Array.Empty<ConfigMgrCacheElement>();
        }

        dynamic? manager = null;
        dynamic? cacheInfo = null;
        try
        {
            manager = Activator.CreateInstance(type);
            cacheInfo = manager!.GetCacheInfo();
            return ReadElements(cacheInfo!);
        }
        finally
        {
            if (cacheInfo is not null)
            {
                Marshal.FinalReleaseComObject((object)cacheInfo);
            }

            if (manager is not null)
            {
                Marshal.FinalReleaseComObject((object)manager);
            }
        }
    }

    private List<ConfigMgrCacheElement> ReadElements(dynamic cacheInfo)
    {
        var result = new List<ConfigMgrCacheElement>();
        try
        {
            foreach (dynamic element in cacheInfo.GetCacheElements())
            {
                result.Add(ToElement(element));
            }

            return result;
        }
        catch (Exception ex) when (ex is RuntimeBinderException or InvalidCastException)
        {
            // Some client versions do not support dynamic enumeration. Iterate as IEnumerable instead.
            _log.Warning(ex, "ConfigMgr cache enumeration fell back to IEnumerable.");
            result.Clear();
            foreach (object element in (IEnumerable)cacheInfo.GetCacheElements())
            {
                result.Add(ToElement(element));
            }

            return result;
        }
    }

    private static ConfigMgrCacheElement ToElement(dynamic element)
    {
        string cacheElementId = (string)element.CacheElementId;
        string contentId = (string)element.ContentId;
        string location = (string)element.Location;
        long sizeBytes = (long)element.ContentSize * 1024L;                  // ContentSize is in KB
        DateTime lastReferenceUtc = ((DateTime)element.LastReferenceTime).ToUniversalTime();
        int referenceCount = (int)element.ReferenceCount;
        return new ConfigMgrCacheElement(cacheElementId, contentId, location, sizeBytes, lastReferenceUtc, referenceCount);
    }

    /// <summary>Runs the work on a dedicated STA thread and rethrows any failure on the caller's thread.</summary>
    private static T RunOnSta<T>(Func<T> work)
    {
        T? result = default;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        {
            IsBackground = true,
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return result!;
    }
}
