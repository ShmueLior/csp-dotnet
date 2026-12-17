namespace CraftSharingProtocol.Integrity;

/// <summary>
/// One file of a Craft revision as received: its path relative to the revision root, exact bytes and executable state.
/// </summary>
/// <param name="Path">The path relative to the revision root, for example <c>CRAFT.md</c> or <c>scripts/run.sh</c>.</param>
/// <param name="Content">The exact bytes as received.</param>
/// <param name="Executable">The portable executable state: <see langword="true"/> on POSIX when any executable bit is set.</param>
public sealed record RevisionFile(string Path, ReadOnlyMemory<byte> Content, bool Executable);
