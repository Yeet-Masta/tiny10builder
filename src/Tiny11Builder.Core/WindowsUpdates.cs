using System.Security.Cryptography;

namespace Tiny11Builder.Core;

public sealed record UpdatePackageResult(string Name, long Bytes, string Sha256, string Outcome);

public static class WindowsUpdates
{
    public static long ValidateSources(BuildRecipe recipe)
    {
        recipe.ValidateOptions();
        long bytes = 0;
        foreach (var package in recipe.UpdatePackages)
        {
            var path = PathSafety.Full(package);
            PathSafety.RejectReparsePoints(path);
            if (!File.Exists(path)) throw new FileNotFoundException("A selected Windows update package is missing.", path);
            var length = new FileInfo(path).Length;
            if (length == 0) throw new InvalidDataException($"The Windows update package is empty: {Path.GetFileName(path)}");
            bytes = checked(bytes + length);
        }
        return bytes;
    }

    /// <summary>
    /// Windows 10 images older than KB5028244 (July 2023) need the standalone servicing stack update KB5031539 before a
    /// current cumulative update can be added offline (https://support.microsoft.com/help/5031539). Returns guidance when
    /// the package at <paramref name="index"/> would be applied without it.
    /// </summary>
    internal static string? MissingServicingStack(BuildRecipe recipe, WindowsImage image, int index) =>
        recipe.UpdatePackages.Length == 0 || !WindowsImageIdentity.IsWindows10(image) || image.Version.Revision >= 3271 ||
        recipe.UpdatePackages.Take(index + 1).Any(path => Path.GetFileName(path).Contains("KB5031539", StringComparison.OrdinalIgnoreCase)) ? null :
            $"This Windows 10 image ({image.Version.Build}.{image.Version.Revision}) predates July 2023. " +
            "Add servicing stack update KB5031539 to the list before the cumulative update.";

    internal static async Task<IReadOnlyList<UpdatePackageResult>> StageAsync(BuildRecipe recipe, string job,
        Action<string> log, CancellationToken token)
    {
        ValidateSources(recipe);
        var directory = Path.Combine(job, "updates");
        Directory.CreateDirectory(directory);
        var result = new List<UpdatePackageResult>();
        for (var i = 0; i < recipe.UpdatePackages.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = PathSafety.Full(recipe.UpdatePackages[i]);
            PathSafety.RejectReparsePoints(source);
            var target = Path.Combine(directory, i.ToString("D3"), Path.GetFileName(source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            // DISM sees only this selected package, not other packages in the user's Downloads folder.
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous);
            await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous))
                await input.CopyToAsync(output, token).ConfigureAwait(false);
            input.Position = 0;
            var expected = Convert.ToHexString(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
            await using var staged = File.OpenRead(target);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(staged, token).ConfigureAwait(false));
            if (actual != expected) throw new IOException("The staged Windows update package failed its SHA-256 copy check.");
            result.Add(new(Path.GetFileName(source), input.Length, actual, "Staged"));
            log($"Staged Windows update: {Path.GetFileName(source)}; SHA-256 {actual}");
        }
        return result;
    }

    internal static string StagedPath(string job, int index, string name) =>
        Path.Combine(job, "updates", index.ToString("D3"), name);
}
