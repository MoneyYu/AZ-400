using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Contoso.eShop.Core;

public static class ExperimentAllocator
{
    public static string Allocate(string? runId, string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(runId))
        {
            throw new ArgumentException("A run ID is required.", nameof(runId));
        }

        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("A session ID is required.", nameof(sessionId));
        }

        var run = Encoding.UTF8.GetBytes(runId);
        var session = Encoding.UTF8.GetBytes(sessionId);
        var input = new byte[sizeof(int) + run.Length + session.Length];
        BinaryPrimitives.WriteInt32BigEndian(input, run.Length);
        run.CopyTo(input.AsSpan(sizeof(int)));
        session.CopyTo(input.AsSpan(sizeof(int) + run.Length));
        var hash = SHA256.HashData(input);
        return (hash[0] & 1) == 0 ? "VariantA" : "VariantB";
    }
}
