using NUnit.Framework;

namespace com.chham.FindMyDuet.UnitTests;

[TestFixture]
public class DataUrlTests
{
    [Test]
    public void Base64Content()
    {
        Assert.That(DataUrl.Decode("data:text/plain;base64,RzEgWDEw"), Is.EqualTo("G1 X10"u8.ToArray()));
    }

    [Test]
    public void EmptyContent()
    {
        Assert.That(DataUrl.Decode("data:application/octet-stream;base64,"), Is.Empty);
    }

    [TestCase("data:text/plain;base64", TestName = "No separator")]
    [TestCase("data:text/plain;base64,not base64!", TestName = "Invalid base64")]
    [TestCase(null, TestName = "Null")]
    public void MalformedUrlsYieldNull(string dataUrl)
    {
        Assert.That(DataUrl.Decode(dataUrl), Is.Null);
    }
}
