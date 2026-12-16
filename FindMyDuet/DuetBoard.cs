using System.Collections.Generic;

namespace com.chham.FindMyDuet;

/// <summary>Board discovered on the local network</summary>
public class DuetBoard
{
    // RRF's own mDNS responders report FIRMWARE_NAME as product whereas the WiFi modules report "DuetWiFi"
    private const string FirmwareNamePrefix = "RepRapFirmware for ";

    public DuetBoard(string displayName, string url)
    {
        DisplayName = displayName;
        Url = url;
    }

    /// <summary>Name shown in the device list</summary>
    public string DisplayName { get; }

    /// <summary>Address of the web interface including scheme and port</summary>
    public string Url { get; }

    /// <summary>Create a board from a resolved mDNS service</summary>
    /// <param name="serviceName">Name the service was announced under</param>
    /// <param name="product">Value of the product TXT record</param>
    /// <param name="version">Value of the version TXT record</param>
    /// <param name="hostAddress">Address the service resolved to</param>
    /// <param name="port">Port the service listens on</param>
    /// <param name="secure">Whether the service was announced as HTTPS</param>
    /// <returns>The board, or null if the service does not belong to a Duet or has no address</returns>
    public static DuetBoard FromService(string serviceName, string product, string version, string hostAddress, int port, bool secure)
    {
        if (product is null || hostAddress is null || !(product.StartsWith("Duet") || product.StartsWith(FirmwareNamePrefix)))
        {
            return null;
        }

        string address = hostAddress.Contains(':') ? $"[{hostAddress}]" : hostAddress;
        string portSuffix = (port == (secure ? 443 : 80)) ? "" : $":{port}";
        string description = product.StartsWith(FirmwareNamePrefix) ? product[FirmwareNamePrefix.Length..] : product;
        string displayName = version is null ?$"{serviceName} ({description})" : $"{serviceName} ({description} {version})";
        return new DuetBoard(displayName, $"{(secure ? "https" : "http")}://{address}{portSuffix}");
    }

    /// <summary>Pick the address to connect to from the ones a service resolved to</summary>
    /// <param name="addresses">Resolved IPv4 and IPv6 addresses, null entries are skipped</param>
    /// <returns>The first IPv4 address, else the first IPv6 address, else null</returns>
    /// <remarks>Boards are reachable over both protocols but IPv4 is the safer bet on a home network</remarks>
    public static string SelectHostAddress(IEnumerable<string> addresses)
    {
        string fallback = null;
        foreach (string address in addresses)
        {
            if (address is not null)
            {
                if (!address.Contains(':'))
                {
                    return address;
                }
                fallback ??= address;
            }
        }
        return fallback;
    }

    public override string ToString()
    {
        return DisplayName;
    }

    public override bool Equals(object obj)
    {
        return obj is DuetBoard other && Url == other.Url;
    }

    public override int GetHashCode()
    {
        return Url.GetHashCode();
    }
}
