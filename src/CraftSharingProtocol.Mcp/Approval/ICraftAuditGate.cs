using System.Text.Json.Serialization;
using CraftSharingProtocol.Identifiers;

namespace CraftSharingProtocol.Mcp.Approval;

/// <summary>
/// Decides whether a revision has a passing audit for a scope. Today the only audit is a human review of the full
/// <c>CRAFT.md</c> (<see cref="ApprovalLedger"/>); an automated auditor can implement this later.
/// </summary>
internal interface ICraftAuditGate
{
    /// <summary>Returns the passing audit bound to exactly this digest and scope, or null.</summary>
    ApprovalRecord? Find(RevisionDigest digest, string scope);

    /// <summary>Records a passing audit. Records are only appended, never changed or removed.</summary>
    void Record(ApprovalRecord record);
}

/// <summary>One passing audit, bound to the full revision digest it covered.</summary>
internal sealed record ApprovalRecord(
    [property: JsonPropertyName("digest")] string Digest,
    [property: JsonPropertyName("scope")] string Scope,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("at")] DateTimeOffset At,
    [property: JsonPropertyName("reviewer")] string Reviewer,
    [property: JsonPropertyName("craft")] string Craft)
{
    /// <summary>The scope for delivering a craft's guide text to an agent.</summary>
    internal const string GuideScope = "guide";

    /// <summary>Approved in an MCP elicitation form.</summary>
    internal const string ElicitationMethod = "human:elicitation";

    /// <summary>Approved with <c>craft-sharing-mcp review</c> in an interactive terminal.</summary>
    internal const string CliMethod = "human:cli";

    /// <summary>A new guide approval for a pinned craft, by the current OS user, now.</summary>
    internal static ApprovalRecord ForGuide(CraftUri pinned, RevisionDigest digest, string method) =>
        new(digest.Value, GuideScope, method, DateTimeOffset.UtcNow, Environment.UserName, pinned.Value);
}
