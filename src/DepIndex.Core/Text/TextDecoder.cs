using System.Text;

namespace DepIndex.Core.Text;

public sealed record DecodedText(string Text, string Encoding);

/// <summary>
/// Decodes source bytes: UTF-8 first; EBCDIC (IBM-037) when the bytes look like EBCDIC; else Windows-1252.
/// Mainframe sources in Git are usually ASCII or UTF-8, but raw EBCDIC exports happen.
/// </summary>
public static class TextDecoder
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    static TextDecoder() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static DecodedText Decode(byte[] bytes)
    {
        try
        {
            var text = StrictUtf8.GetString(bytes);
            return new DecodedText(text.TrimStart('﻿'), "utf-8");
        }
        catch (DecoderFallbackException)
        {
            return LooksLikeEbcdic(bytes)
                ? new DecodedText(Encoding.GetEncoding(37).GetString(bytes), "ibm037")
                : new DecodedText(Encoding.GetEncoding(1252).GetString(bytes), "windows-1252");
        }
    }

    /// <summary>EBCDIC text has many 0x40 (space) bytes and almost no ASCII spaces.</summary>
    private static bool LooksLikeEbcdic(byte[] bytes)
    {
        var ebcdicSpaces = bytes.Count(b => b == 0x40);
        var asciiSpaces = bytes.Count(b => b == 0x20);
        return ebcdicSpaces > bytes.Length / 10 && asciiSpaces < ebcdicSpaces / 10;
    }
}
