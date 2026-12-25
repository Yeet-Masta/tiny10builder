using System.Runtime.Versioning;
using Tiny11Builder.Core;
using Xunit;

namespace Tiny11Builder.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class Windows10Tests
{
    private const string InternetExplorer = "Internet-Explorer-Optional-amd64";

    private static bool Disables(IReadOnlyList<string> args) =>
        args.Contains("/Disable-Feature") && args.Contains("/FeatureName:" + InternetExplorer);

    /// <summary>An image whose Internet Explorer removal, like other feature changes, stays pending until first boot.</summary>
    private static BuildEngine PendingInternetExplorer(BuildFixture fixture)
    {
        var disabled = false;
        return new(new CommandResultRunner(fixture.Runner, args =>
        {
            disabled |= Disables(args);
            if (args.Contains("/Get-Features"))
                return new(0, $"Feature Name : {InternetExplorer}\nState : {(disabled ? "Disable Pending" : "Enabled")}\n");
            return disabled && args.Contains("/StartComponentCleanup") ? new(BuildEngine.PendingOperationsExitCode, "Error: 0x800f0806") : null;
        }), new FakeMediaFactory(), fixture.Registry, fixture.Operations, new FakeHost());
    }

    private static string[] Packages(BuildFixture fixture, params string[] names) => names.Select(name =>
    {
        var path = Path.Combine(fixture.Root, name);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tiny11_cleans_components_before_a_pending_Internet_Explorer_removal_and_keeps_the_component_store(bool turbo)
    {
        using var fixture = new BuildFixture(19045);
        var recipe = fixture.Recipe with
        {
            Mode = BuildMode.Tiny11, SelectedOptions = CleanupCatalog.ForMode(BuildMode.Tiny11), TurboMode = turbo
        };
        var result = await PendingInternetExplorer(fixture).BuildAsync(recipe, null, CancellationToken.None);

        Assert.True(File.Exists(result.IsoPath));
        Assert.Empty(result.Warnings);
        var cleanup = fixture.Events.FindIndex(e => e.Contains("/StartComponentCleanup"));
        var disable = fixture.Events.FindIndex(e => e.Contains("/FeatureName:" + InternetExplorer));
        Assert.True(cleanup >= 0 && cleanup < disable);
        Assert.Single(fixture.Runner.Calls, Disables);
        Assert.DoesNotContain(fixture.Events, e => e.Contains("/ResetBase"));
        Assert.True(fixture.Operations.KeptComponentStore);
    }

    [Fact]
    public async Task Core_keeps_Internet_Explorer_because_pending_work_would_block_its_pruning()
    {
        using var fixture = new BuildFixture(19045);
        var recipe = fixture.Recipe with { Flavor = BuildFlavor.Core, CoreAcknowledged = true, SelectedOptions = ["legacy", "cleanup"] };
        var result = await PendingInternetExplorer(fixture).BuildAsync(recipe, null, CancellationToken.None);

        Assert.True(File.Exists(result.IsoPath));
        Assert.DoesNotContain(fixture.Runner.Calls, Disables);
        Assert.Contains("TrimCore", fixture.Events);
        Assert.False(fixture.Operations.KeptComponentStore);
        Assert.Contains("Kept: disabling it may leave pending operations", File.ReadAllText(Path.Combine(result.WorkDirectory, "build.log")));
    }

    [Fact]
    public async Task Windows_11_builds_keep_their_existing_order_and_payload_removal()
    {
        using var fixture = new BuildFixture(26200);
        await fixture.Engine.BuildAsync(fixture.Recipe with { SelectedOptions = ["edge-files"] }, null, CancellationToken.None);
        Assert.False(fixture.Operations.KeptComponentStore);
    }

    [Fact]
    public async Task A_refused_cumulative_update_on_old_media_names_the_missing_servicing_stack()
    {
        using var fixture = new BuildFixture(19045);
        var recipe = fixture.Recipe with { UpdatePackages = Packages(fixture, "windows10.0-kb5143583-x64.msu") };
        var engine = new BuildEngine(new CommandResultRunner(fixture.Runner, args =>
            args.Contains("/Add-Package") ? new(unchecked((int)0x800F0823), "Error: 0x800f0823") : null),
            new FakeMediaFactory(), fixture.Registry, fixture.Operations, new FakeHost());
        var failure = await Assert.ThrowsAsync<BuildFailureException>(() => engine.BuildAsync(recipe, null, CancellationToken.None));

        Assert.Contains("KB5031539", failure.Message);
        Assert.Contains("0x800f0823", failure.Message);
        Assert.Contains(fixture.Runner.Calls, args => args.Contains("/Discard"));
        Assert.False(File.Exists(recipe.OutputPath));
    }

    [Fact]
    public void Servicing_stack_guidance_covers_only_old_Windows_10_images_without_it()
    {
        using var fixture = new BuildFixture(19045);
        var image = CompatibilityTests.Image(19045);
        var current = image with { Version = new(10, 0, 19045, 3271) };
        var update = fixture.Recipe with { UpdatePackages = Packages(fixture, "windows10.0-kb5143583-x64.msu", "windows10.0-KB5031539-x64.msu") };
        var ordered = update with { UpdatePackages = update.UpdatePackages.Reverse().ToArray() };

        Assert.NotNull(WindowsUpdates.MissingServicingStack(update, image, 0));
        Assert.Null(WindowsUpdates.MissingServicingStack(ordered, image, 0));
        Assert.Null(WindowsUpdates.MissingServicingStack(ordered, image, 1));
        Assert.Null(WindowsUpdates.MissingServicingStack(update, current, 0));
        Assert.Null(WindowsUpdates.MissingServicingStack(update, CompatibilityTests.Image(22621), 0));
        Assert.Null(WindowsUpdates.MissingServicingStack(fixture.Recipe, image, 0));
    }

    [Fact]
    public async Task Missing_NET_3_5_media_is_refused_before_any_work_starts()
    {
        using var fixture = new BuildFixture(19045);
        Directory.CreateDirectory(Path.Combine(fixture.Source, "sources", "sxs"));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            fixture.Engine.BuildAsync(fixture.Recipe with { EnableNetFx3 = true }, null, CancellationToken.None));
        Assert.DoesNotContain(fixture.Runner.Calls, args => args.Contains("/Export-Image") || args.Contains("/Mount-Image"));
    }
}
