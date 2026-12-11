using avgstef.App.ViewModels;
using avgstef.Core.Optimization;
using avgstef.Core.Results;
using avgstef.Infrastructure.Software;
using avgstef.Modules.Optimization;
using avgstef.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

public sealed class AppxLogoResolverTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "avgstef-appx-" + Guid.NewGuid().ToString("N"));

        public TempFolder() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private void WriteManifest(string visualAttributes, string properties = "<Logo>Assets\\StoreLogo.png</Logo>")
        => File.WriteAllText(Path.Combine(_temp.Path, "AppxManifest.xml"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                     xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
              <Properties><DisplayName>ms-resource:AppName</DisplayName>{properties}</Properties>
              <Applications><Application Id="App"><uap:VisualElements {visualAttributes} /></Application></Applications>
            </Package>
            """);

    private string Asset(string name, int bytes = 64)
    {
        var path = Path.Combine(_temp.Path, "Assets", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public void Prefers_the_small_unplated_variant()
    {
        WriteManifest("DisplayName=\"Weather\" Square44x44Logo=\"Assets\\Square44x44Logo.png\"");
        Asset("Square44x44Logo.scale-200.png");
        var best = Asset("Square44x44Logo.targetsize-48_altform-unplated.png");
        Asset("Square44x44Logo.targetsize-48_contrast-black.png");

        var look = AppxLogoResolver.Resolve(_temp.Path);

        Assert.Equal(best, look.LogoPath);
        Assert.Equal("Weather", look.DisplayName);
    }

    [Fact]
    public void Falls_back_to_the_store_logo_and_ignores_resource_names()
    {
        WriteManifest("DisplayName=\"ms-resource:Title\"");
        var store = Asset("StoreLogo.png");

        var look = AppxLogoResolver.Resolve(_temp.Path);

        Assert.Equal(store, look.LogoPath);
        Assert.Null(look.DisplayName);
    }

    [Fact]
    public void Never_leaves_the_install_folder()
    {
        WriteManifest("Square44x44Logo=\"..\\..\\Windows\\evil.png\"", properties: string.Empty);
        Assert.Null(AppxLogoResolver.Resolve(_temp.Path).LogoPath);
    }

    [Fact]
    public void Missing_folders_and_manifests_are_handled()
    {
        Assert.Null(AppxLogoResolver.Resolve(null).LogoPath);
        Assert.Null(AppxLogoResolver.Resolve(Path.Combine(_temp.Path, "missing")).LogoPath);
    }

    [Theory]
    [InlineData("Microsoft.WindowsCalculator", "Windows Calculator")]
    [InlineData("Clipchamp.Clipchamp", "Clipchamp")]
    [InlineData("Microsoft.BingNews", "Bing News")]
    [InlineData("SpotifyAB.SpotifyMusic", "Spotify Music")]
    public void Package_names_become_readable(string package, string expected)
        => Assert.Equal(expected, AppxLogoResolver.FriendlyName(package));
}

public class HomeProcessorTests
{
    [Theory]
    [InlineData("Intel(R) Core(TM) i7-12700K CPU @ 3.60GHz", "Intel Core i7-12700K @ 3.60GHz")]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor   ", "AMD Ryzen 7 7800X3D 8-Core Processor")]
    [InlineData("", "Processor not reported")]
    public void Processor_names_are_tidied(string raw, string expected)
        => Assert.Equal(expected, HomeViewModel.CleanProcessorName(raw));
}

public class TweakServiceKeyTests
{
    [Fact]
    public async Task Service_tweaks_skip_services_that_are_not_installed_and_never_create_them()
    {
        var registry = new FakeRegistry();
        var system = new FakeSystemInfoProvider { Elevated = true };
        var engine = new TweakEngine(registry, new InMemoryBackupStore(), system, NullLogger<TweakEngine>.Instance, TimeProvider.System);
        var xbox = TweakCatalog.All.Single(t => t.Id == "services.xbox");

        var status = Assert.Single(await engine.GetStatusAsync([xbox]));
        Assert.Equal(TweakState.Unsupported, status.State);

        var result = await engine.ApplyAsync(xbox);
        Assert.False(result.Succeeded);
        Assert.False(registry.KeyExists(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\XblAuthManager"));
    }

    [Fact]
    public async Task Service_tweaks_change_only_the_installed_services_and_undo_them()
    {
        var registry = new FakeRegistry();
        registry.Seed(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\XblAuthManager", "Start", RegistryValueType.DWord, 3);
        var system = new FakeSystemInfoProvider { Elevated = true };
        var engine = new TweakEngine(registry, new InMemoryBackupStore(), system, NullLogger<TweakEngine>.Instance, TimeProvider.System);
        var xbox = TweakCatalog.All.Single(t => t.Id == "services.xbox");

        Assert.True((await engine.ApplyAsync(xbox)).Succeeded);
        Assert.Equal(4, registry.Read(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\XblAuthManager", "Start").Value);
        Assert.False(registry.KeyExists(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\XblGameSave"));
        Assert.Equal(TweakState.Applied, Assert.Single(await engine.GetStatusAsync([xbox])).State);

        Assert.True((await engine.RevertAsync(xbox)).Succeeded);
        Assert.Equal(3, registry.Read(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\XblAuthManager", "Start").Value);
    }

    [Fact]
    public void Disabled_throttling_is_stored_as_0xFFFFFFFF()
    {
        var throttling = TweakCatalog.All.Single(t => t.Id == "net.throttling-index").Changes[0];
        Assert.Equal((object)(-1), throttling.Value);
    }
}
