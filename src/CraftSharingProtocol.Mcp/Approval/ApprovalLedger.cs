using System.Text;
using System.Text.Json;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Mcp.Approval;

/// <summary>
/// The approval ledger: an append-only JSON Lines file, one <see cref="ApprovalRecord"/> per line, by default under
/// LocalApplicationData/csp-dotnet/, outside any project or store. A record only ever matches its own full digest
/// and scope. Lines that do not parse are ignored, so a damaged line never approves anything.
/// </summary>
/// <remarks>
/// Known limit: a process that can write any local file (for example an agent with unrestricted shell access) can
/// write this file too. Keeping it outside the workspace and requiring a TTY for <c>review</c> raise the bar; they do
/// not stop such a process.
/// </remarks>
internal sealed class ApprovalLedger(string path) : ICraftAuditGate
{
    internal const string FileName = "approvals.jsonl";

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = false };

    internal string Path { get; } = path;

    /// <summary>The default ledger path under LocalApplicationData/csp-dotnet/.</summary>
    internal static string DefaultPath() =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "csp-dotnet", FileName);

    public ApprovalRecord? Find(RevisionDigest digest, string scope)
    {
        if (!File.Exists(Path))
        {
            return null;
        }

        using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            ApprovalRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<ApprovalRecord>(line, s_json);
            }
            catch (JsonException)
            {
                continue;
            }

            if (record is not null
                && string.Equals(record.Digest, digest.Value, StringComparison.Ordinal)
                && string.Equals(record.Scope, scope, StringComparison.Ordinal)
                && record.Method is ApprovalRecord.ElicitationMethod or ApprovalRecord.CliMethod)
            {
                return record;
            }
        }

        return null;
    }

    public void Record(ApprovalRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!RevisionDigest.TryParse(record.Digest, out _))
        {
            throw new ArgumentException("An approval must name a full revision digest.", nameof(record));
        }

        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // One write per record in append mode, so concurrent writers (serve and review) never interleave a line.
        var line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(record, s_json) + "\n");
        using var stream = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        stream.Write(line);
    }
}
