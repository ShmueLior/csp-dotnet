using System.Security.Cryptography;
using CraftSharingProtocol.Identifiers;
using CraftSharingProtocol.Model;

namespace CraftSharingProtocol.Integrity;

/// <summary>
/// A Craft manifest that passed data-model 7.2 steps 1 and 2: its shape, paths and sizes are valid and its digest
/// matches the expected revision digest. Listed files are verified against it with <see cref="VerifyFile"/>.
/// </summary>
public sealed class VerifiedManifest
{
    private const string Rule = "data-model.md#digest-and-verification";

    internal VerifiedManifest(RevisionDigest digest, CraftManifest manifest)
    {
        Digest = digest;
        Manifest = manifest;
    }

    /// <summary>The revision digest: the manifest digest that matched the expected digest.</summary>
    public RevisionDigest Digest { get; }

    /// <summary>The validated manifest.</summary>
    public CraftManifest Manifest { get; }

    /// <summary>Returns whether the manifest lists <paramref name="path"/> as <c>CRAFT.md</c> or an asset.</summary>
    /// <param name="path">The path relative to the revision root.</param>
    /// <returns><see langword="true"/> when the path is listed.</returns>
    public bool IsListed(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path == RevisionVerifier.DocumentPath || Manifest.Assets.ContainsKey(path);
    }

    /// <summary>
    /// Verifies one listed file (step 4): its byte length, SHA-256 and executable state must match the manifest.
    /// </summary>
    /// <param name="path">The path relative to the revision root.</param>
    /// <param name="content">The exact bytes.</param>
    /// <param name="executable">The file's portable executable state.</param>
    /// <exception cref="RevisionVerificationException">The path is not listed (<see cref="VerificationStep.FileSet"/>) or the file does not match (<see cref="VerificationStep.FileIntegrity"/>).</exception>
    public void VerifyFile(string path, ReadOnlySpan<byte> content, bool executable)
    {
        var (sha256, size, expectedExecutable) = Lookup(path);
        var errors = new List<ValidationError>();
        var pointer = Pointer(path);
        if (content.Length != size)
        {
            errors.Add(new ValidationError(Rule, pointer, content.Length > size
                ? $"'{path}' exceeds its declared size of {size} bytes."
                : $"'{path}' has {content.Length} bytes, but the manifest declares {size}."));
        }
        else if (!string.Equals(Hex(content), sha256, StringComparison.Ordinal))
        {
            errors.Add(new ValidationError(Rule, pointer, $"The SHA-256 of '{path}' does not match the manifest."));
        }

        if (executable != expectedExecutable)
        {
            errors.Add(new ValidationError(Rule, pointer, $"The executable state of '{path}' does not match the manifest."));
        }

        if (errors.Count > 0)
        {
            throw new RevisionVerificationException(VerificationStep.FileIntegrity, errors);
        }
    }

    /// <summary>
    /// Verifies an asset against this manifest before anyone parses, renders, executes, materializes or shows it.
    /// </summary>
    /// <param name="path">The asset path relative to the revision root.</param>
    /// <param name="content">The exact bytes.</param>
    /// <param name="executable">The file's portable executable state.</param>
    /// <exception cref="RevisionVerificationException">The path is not a listed asset, or the bytes do not match.</exception>
    public void VerifyAsset(string path, ReadOnlySpan<byte> content, bool executable)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!Manifest.Assets.ContainsKey(path))
        {
            throw NotListed(path, "is not an asset listed in the manifest");
        }

        VerifyFile(path, content, executable);
    }

    /// <summary>
    /// Reads a listed file from a stream and verifies it. Reading stops one byte after the declared size,
    /// so an oversized file is never read in full.
    /// </summary>
    /// <param name="path">The path relative to the revision root.</param>
    /// <param name="stream">The file content.</param>
    /// <param name="executable">The file's portable executable state.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The verified bytes.</returns>
    /// <exception cref="RevisionVerificationException">The path is not listed, or the bytes do not match.</exception>
    public async Task<byte[]> ReadFileAsync(string path, Stream stream, bool executable, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var size = (int)Lookup(path).Size;
        var buffer = new byte[size];
        var read = 0;
        while (read < size)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        if (read == size && await stream.ReadAsync(new byte[1], cancellationToken).ConfigureAwait(false) > 0)
        {
            throw new RevisionVerificationException(VerificationStep.FileIntegrity,
                [new ValidationError(Rule, Pointer(path), $"'{path}' exceeds its declared size of {size} bytes.")]);
        }

        VerifyFile(path, buffer.AsSpan(0, read), executable);
        return buffer;
    }

    internal static string Hex(ReadOnlySpan<byte> content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    private static string Pointer(string path) =>
        path == RevisionVerifier.DocumentPath ? "/craft_document" : ResourceReader.Pointer("/assets", path);

    private static RevisionVerificationException NotListed(string path, string reason) =>
        new(VerificationStep.FileSet, [new ValidationError(Rule, string.Empty, $"'{path}' {reason}.")]);

    private (string Sha256, long Size, bool Executable) Lookup(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path == RevisionVerifier.DocumentPath)
        {
            return (Manifest.CraftDocumentSha256, Manifest.CraftDocumentSize, false);
        }

        return Manifest.Assets.TryGetValue(path, out var asset)
            ? (asset.Sha256, asset.Size, asset.Executable)
            : throw NotListed(path, "is not listed in the manifest");
    }
}
