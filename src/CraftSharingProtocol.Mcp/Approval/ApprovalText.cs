using System.Globalization;
using System.Text;
using CraftSharingProtocol.Mcp.Backend;

namespace CraftSharingProtocol.Mcp.Approval;

/// <summary>All approval wording, in one place so it is easy to review and change.</summary>
internal static class ApprovalText
{
    /// <summary>The largest <c>CRAFT.md</c>, in bytes, shown in an elicitation form. Larger ones go to the CLI.</summary>
    internal const int ElicitationCap = 16 * 1024;

    /// <summary>The single required boolean in the elicitation form.</summary>
    internal const string ApproveField = "approve";

    internal const string ApproveTitle = "let the AI agent read and follow this exact revision";

    internal const string NotApproved =
        "Not approved. The craft content was not returned. This is not final: if the user wants to review and approve "
        + "this craft, call csp_get_craft again with the same craft to show the approval form again.";

    internal const string RedirectedInput =
        "review needs an interactive terminal: stdin is redirected. Run it yourself in a terminal.";

    internal const string NothingRecorded = "Not approved. Nothing was recorded.";

    internal static string ReviewCommand(string pinnedCraft) => $"craft-sharing-mcp review {pinnedCraft}";

    internal static string ApprovalRequired(string pinnedCraft, bool overCap) =>
        (overCap
            ? $"Approval required. CRAFT.md is over {ElicitationCap / 1024} KiB, too large for an approval form."
            : "Approval required. This host cannot show an approval form.")
        + " Ask the user to run this in their own terminal, review the full CRAFT.md and approve it, then call csp_get_craft again: "
        + ReviewCommand(pinnedCraft);

    internal static string CliPrompt(string digest) =>
        $"Approve this exact revision ({digest}) for agent use? Only answer y if you reviewed the full CRAFT.md above. [y/N] ";

    internal static string CliApproved(string digest) => $"Approved. Recorded {ApprovalRecord.CliMethod} for {digest}.";

    /// <summary>The text a human reviews: identity, lifecycle, size, then the full <c>CRAFT.md</c>.</summary>
    internal static string Review(string store, FetchedCraft craft)
    {
        var text = new StringBuilder();
        text.Append("Review before the agent may read this craft. Approving binds to this exact revision digest only.\n")
            .Append("Store: ").Append(store).Append('\n')
            .Append("Craft: ").Append(Visible(craft.Metadata.Name)).Append('\n')
            .Append("CraftUri: ").Append(craft.Craft.Value).Append('\n')
            .Append("Digest: ").Append(craft.Digest.Value).Append('\n')
            .Append("Lifecycle: ").Append(craft.Lifecycle).Append('\n');
        foreach (var label in craft.LifecycleLabels)
        {
            text.Append("  ").Append(Visible(label)).Append('\n');
        }

        if (craft.UntrustedReason is { } reason)
        {
            text.Append("  ").Append(Visible(CraftSharingProtocol.Lifecycle.LifecycleLabels.UntrustedReason(reason))).Append('\n');
        }

        text.Append("CRAFT.md size: ").Append(craft.DocumentSize.ToString(CultureInfo.InvariantCulture)).Append(" bytes")
            .Append(craft.DocumentIsExact
                ? " (shown below byte for byte)"
                : " (shown below as the canonical rendering of the verified frontmatter and the exact body)")
            .Append('\n')
            .Append("Control and invisible format characters are shown as <U+XXXX>.\n")
            .Append("--- full CRAFT.md ---\n");
        var document = Visible(craft.Document);
        var fence = Fence(document);
        text.Append(fence).Append("markdown\n").Append(document);
        if (!document.EndsWith('\n'))
        {
            text.Append('\n');
        }

        return text.Append(fence).Append("\n--- end of CRAFT.md ---").ToString();
    }

    /// <summary>
    /// A backtick fence longer than the longest backtick run in <paramref name="content"/> (at least three), so the
    /// content cannot close the fence and every part of it, comments and links included, renders as literal text.
    /// </summary>
    internal static string Fence(string content)
    {
        int longest = 0, run = 0;
        foreach (var c in content)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return new string('`', Math.Max(3, longest + 1));
    }

    /// <summary>
    /// Shows control and invisible format characters (terminal escapes, bidi overrides, zero-width characters) as
    /// <c>&lt;U+XXXX&gt;</c> so they cannot hide or reorder what the reviewer reads. Line feeds and tabs stay.
    /// </summary>
    internal static string Visible(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.Value is '\n' or '\t')
            {
                text.Append((char)rune.Value);
            }
            else if (Rune.IsControl(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                text.Append("<U+").Append(rune.Value.ToString("X4", CultureInfo.InvariantCulture)).Append('>');
            }
            else
            {
                text.Append(rune.ToString());
            }
        }

        return text.ToString();
    }
}
