using System.Security.Cryptography;
using System.Text;

namespace DepIndex.Core.Sources;

/// <summary>The Git blob id: SHA-1 of "blob {length}\0{content}". Equal to the Azure DevOps item objectId (decision D20).</summary>
public static class GitBlob
{
    public static string Sha1(byte[] content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {content.Length}\0"));
        hash.AppendData(content);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
