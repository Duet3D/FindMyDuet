using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Net.Nsd;

namespace com.chham.FindMyDuet;

/// <summary>Finds Duet boards on the local network via mDNS</summary>
public class MDNSFinder
{
    private const string HttpService = "_http._tcp";
    private const string HttpsService = "_https._tcp";

    private readonly NsdManager _nsdManager;

    // The platform resolves one service at a time, so requests have to be queued
    private readonly SemaphoreSlim _resolveLock = new(1, 1);

    private DiscoveryListener _httpListener, _httpsListener;

    public MDNSFinder(Context context)
    {
        _nsdManager = (NsdManager)context.GetSystemService(Context.NsdService);
    }

    /// <summary>Raised from a background thread for every board found while discovery is running</summary>
    public event Action<DuetBoard> BoardFound;

    /// <summary>Whether discovery is currently running</summary>
    public bool IsRunning => _httpListener is not null;

    /// <summary>Start listening for boards until <see cref="Stop"/> is called</summary>
    /// <remarks>Does nothing when discovery is already running - tearing the listeners down and
    /// registering new ones in the same breath leaves the platform with discovery stopped</remarks>
    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        _httpListener = new DiscoveryListener(this, false);
        _httpsListener = new DiscoveryListener(this, true);
        _nsdManager.DiscoverServices(HttpService, NsdProtocol.DnsSd, _httpListener);
        _nsdManager.DiscoverServices(HttpsService, NsdProtocol.DnsSd, _httpsListener);
    }

    /// <summary>Stop listening for boards</summary>
    public void Stop()
    {
        _httpListener?.Stop(_nsdManager);
        _httpsListener?.Stop(_nsdManager);
        _httpListener = _httpsListener = null;
    }

    private async Task ResolveAsync(NsdServiceInfo serviceInfo, bool secure)
    {
        await _resolveLock.WaitAsync();
        try
        {
            ResolveListener listener = new();
            // ResolveService and NsdServiceInfo.Host are deprecated in favour of RegisterServiceInfoCallback,
            // which needs API 34 - they still work and keep this to one code path down to the minimum SDK
#pragma warning disable CA1422
            _nsdManager.ResolveService(serviceInfo, listener);
#pragma warning restore CA1422

            DuetBoard board = GetBoard(await listener.Resolved, secure);
            if (board is not null)
            {
                BoardFound?.Invoke(board);
            }
        }
        finally
        {
            _resolveLock.Release();
        }
    }

    private static DuetBoard GetBoard(NsdServiceInfo service, bool secure)
    {
        if (service is null)
        {
            return null;
        }
        return DuetBoard.FromService(service.ServiceName, GetAttribute(service, "product"), GetAttribute(service, "version"), GetHostAddress(service), service.Port, secure);
    }

    // Only Android 14 reports more than the single address the platform happens to have picked
    private static string GetHostAddress(NsdServiceInfo service)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            // Compared as strings because JNI hands back the InetAddress base type, so an Inet4Address type check does not hold
            return DuetBoard.SelectHostAddress(service.HostAddresses.Select(address => address.HostAddress));
        }

#pragma warning disable CA1422
        return service.Host?.HostAddress;
#pragma warning restore CA1422
    }

    private static string GetAttribute(NsdServiceInfo service, string key)
    {
        return service.Attributes.TryGetValue(key, out byte[] value) && value is not null ? Encoding.UTF8.GetString(value) : null;
    }

    private class DiscoveryListener : Java.Lang.Object, NsdManager.IDiscoveryListener
    {
        private readonly MDNSFinder _finder;
        private readonly bool _secure;

        public DiscoveryListener(MDNSFinder finder, bool secure)
        {
            _finder = finder;
            _secure = secure;
        }

        public void Stop(NsdManager manager)
        {
            try
            {
                // Unconditional because a listener whose OnDiscoveryStarted has not fired yet would
                // otherwise be left registered, and a leaked listener wedges discovery for the session
                manager.StopServiceDiscovery(this);
            }
            catch (Java.Lang.IllegalArgumentException)
            {
                // Discovery had already been stopped
            }
        }

        public void OnDiscoveryStarted(string serviceType)
        {
        }

        public void OnDiscoveryStopped(string serviceType)
        {
        }

        public void OnServiceFound(NsdServiceInfo serviceInfo)
        {
            _ = _finder.ResolveAsync(serviceInfo, _secure);
        }

        public void OnServiceLost(NsdServiceInfo serviceInfo)
        {
        }

        public void OnStartDiscoveryFailed(string serviceType, NsdFailure errorCode)
        {
            Console.WriteLine($"ERROR: mDNS discovery of {serviceType} failed ({errorCode})");
        }

        public void OnStopDiscoveryFailed(string serviceType, NsdFailure errorCode)
        {
        }
    }

    private class ResolveListener : Java.Lang.Object, NsdManager.IResolveListener
    {
        private readonly TaskCompletionSource<NsdServiceInfo> _completion = new();

        /// <summary>Completes with the resolved service, or with null if it could not be resolved</summary>
        public Task<NsdServiceInfo> Resolved => _completion.Task;

        public void OnServiceResolved(NsdServiceInfo serviceInfo)
        {
            _completion.TrySetResult(serviceInfo);
        }

        public void OnResolveFailed(NsdServiceInfo serviceInfo, NsdFailure errorCode)
        {
            _completion.TrySetResult(null);
        }
    }
}
