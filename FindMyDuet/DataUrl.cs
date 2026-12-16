using System;

namespace com.chham.FindMyDuet;

/// <summary>Decoder for the data URLs the web interface hands over for saving</summary>
public static class DataUrl
{
    /// <summary>Decode the content of a base64-encoded data URL</summary>
    /// <param name="dataUrl">Data URL as produced by FileReader.readAsDataURL</param>
    /// <returns>The decoded content, or null if the URL is malformed</returns>
    public static byte[] Decode(string dataUrl)
    {
        int separator = dataUrl?.IndexOf(',') ?? -1;
        if (separator < 0)
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(dataUrl[(separator + 1)..]);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
