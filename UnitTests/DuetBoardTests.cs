using NUnit.Framework;

namespace com.chham.FindMyDuet.UnitTests;

[TestFixture]
public class DuetBoardTests
{
    [Test]
    public void RepRapFirmwareResponder()
    {
        DuetBoard board = DuetBoard.FromService("ender6", "RepRapFirmware for Duet 3 MB6HC", "3.7.0", "192.168.1.10", 80, false);
        Assert.That(board, Is.Not.Null);
        Assert.That(board.DisplayName, Is.EqualTo("ender6 (Duet 3 MB6HC 3.7.0)"));
        Assert.That(board.Url, Is.EqualTo("http://192.168.1.10"));
        Assert.That(board.ToString(), Is.EqualTo(board.DisplayName));
    }

    [Test]
    public void WiFiModuleWithoutVersion()
    {
        DuetBoard board = DuetBoard.FromService("duet2", "DuetWiFi", null, "10.0.0.5", 80, false);
        Assert.That(board.DisplayName, Is.EqualTo("duet2 (DuetWiFi)"));
        Assert.That(board.Url, Is.EqualTo("http://10.0.0.5"));
    }

    [TestCase("Printer", TestName = "Unrelated product")]
    [TestCase("RepRapFirmware", TestName = "Firmware name without board")]
    [TestCase(null, TestName = "Missing product")]
    public void NonDuetServicesAreIgnored(string product)
    {
        Assert.That(DuetBoard.FromService("other", product, "1.0", "192.168.1.20", 80, false), Is.Null);
    }

    [Test]
    public void MissingAddressIsIgnored()
    {
        Assert.That(DuetBoard.FromService("ender6", "DuetWiFi", null, null, 80, false), Is.Null);
    }

    [TestCase(80, false, "http://192.168.1.10")]
    [TestCase(8080, false, "http://192.168.1.10:8080")]
    [TestCase(443, true, "https://192.168.1.10")]
    [TestCase(80, true, "https://192.168.1.10:80")]
    [TestCase(443, false, "http://192.168.1.10:443")]
    public void DefaultPortIsOmitted(int port, bool secure, string url)
    {
        Assert.That(DuetBoard.FromService("ender6", "DuetWiFi", null, "192.168.1.10", port, secure).Url, Is.EqualTo(url));
    }

    [Test]
    public void IPv6AddressIsBracketed()
    {
        Assert.That(DuetBoard.FromService("ender6", "DuetWiFi", null, "fd00::10", 8080, false).Url, Is.EqualTo("http://[fd00::10]:8080"));
    }

    [Test]
    public void BoardsAreEqualByUrl()
    {
        DuetBoard first = new("ender6 (Duet 3 MB6HC 3.7.0)", "http://192.168.1.10"), second = new("ender6 (Duet 3 MB6HC)", "http://192.168.1.10");
        Assert.That(first, Is.EqualTo(second));
        Assert.That(first.GetHashCode(), Is.EqualTo(second.GetHashCode()));
        Assert.That(first, Is.Not.EqualTo(new DuetBoard("ender6", "https://192.168.1.10")));
    }

    [Test]
    public void IPv4IsPreferred()
    {
        Assert.That(DuetBoard.SelectHostAddress(["fe80::1", "fd00::10", "192.168.1.10"]), Is.EqualTo("192.168.1.10"));
    }

    [Test]
    public void FirstIPv6IsTheFallback()
    {
        Assert.That(DuetBoard.SelectHostAddress([null, "fd00::10", "fe80::1"]), Is.EqualTo("fd00::10"));
    }

    [Test]
    public void NoAddressYieldsNull()
    {
        Assert.That(DuetBoard.SelectHostAddress([]), Is.Null);
        Assert.That(DuetBoard.SelectHostAddress([null]), Is.Null);
    }
}
