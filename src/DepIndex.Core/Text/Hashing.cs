using System.Security.Cryptography;
using System.Text;

namespace DepIndex.Core.Text;

public static class Hashing
{
    public static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
