#if NET11_0_OR_GREATER
using System.Buffers.Binary;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Storage;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

public sealed class ResourcePipelineOutputTests
{
	[Fact]
	public async Task FileSystem_OpensMauiAssetsAndOutputRootResources()
	{
		var filesystem = new LinuxFileSystem();
		Assert.True(await filesystem.AppPackageFileExistsAsync("Acceptance/nested.txt"));
		await using (var stream = await filesystem.OpenAppPackageFileAsync("Acceptance/nested.txt"))
		using (var reader = new StreamReader(stream))
			Assert.Equal("GTK resource pipeline acceptance", (await reader.ReadToEndAsync()).Trim());

		foreach (var filename in new[]
		{
			"red.png", "OpenSans-Regular.ttf",
			"BuildContracts/Microsoft.Maui.Platforms.Linux.Gtk4.targets",
			"Microsoft.Maui.Platforms.Linux.Gtk4.Tests.dll",
		})
		{
			Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, filename)));
			Assert.True(await filesystem.AppPackageFileExistsAsync(filename));
			await using var stream = await filesystem.OpenAppPackageFileAsync(filename);
			Assert.True(stream.Length > 0, $"Expected a readable output-root resource: {filename}");
		}

		var priorityName = $"priority-{Guid.NewGuid():N}.txt";
		var rootFile = Path.Combine(AppContext.BaseDirectory, priorityName);
		var assetFile = Path.Combine(AppPackageFiles.AssetRootPath, priorityName);
		try
		{
			File.WriteAllText(rootFile, "output root");
			File.WriteAllText(assetFile, "raw asset");
			await using var stream = await filesystem.OpenAppPackageFileAsync(priorityName);
			using var reader = new StreamReader(stream);
			Assert.Equal("raw asset", await reader.ReadToEndAsync());
		}
		finally
		{
			File.Delete(assetFile);
			File.Delete(rootFile);
		}
	}

	[Fact]
	public void StandardMauiItems_ArePublishedWithoutAppTargets()
	{
		AssertPng("red.png", 16, 16);
		AssertPng("red@2x.png", 32, 32);
		Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "OpenSans-Regular.ttf")));
		Assert.Equal(
			"GTK resource pipeline acceptance",
			File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "maui-assets", "Acceptance", "nested.txt")).Trim());
		Assert.True(File.Exists(Path.Combine(
			AppContext.BaseDirectory, "hicolor", "scalable", "apps", "appicon.svg")));
		Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "splash", "splash.svg")));
	}

	static void AssertPng(string name, int width, int height)
	{
		var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name));
		Assert.True(bytes.Length >= 24);
		Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[..4]);
		Assert.Equal(width, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)));
		Assert.Equal(height, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
	}
}
#endif
