using System.Text.Json;
using DepIndex.Core.Text;

namespace DepIndex.Cobol;

/// <summary>
/// A short hash of parser settings. It is part of the parser version, so a settings change (for example a new
/// ignored name) gives new parse keys and the files are parsed again on the next forced scan.
/// </summary>
internal static class OptionsFingerprint
{
    public static string Of<T>(T options) => Hashing.Sha256Hex(JsonSerializer.Serialize(options))[..12];
}
