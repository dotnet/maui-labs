using Microsoft.Maui.Storage;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Storage;

public class LinuxFileSystem : IFileSystem
{
	public string CacheDirectory
	{
		get
		{
			var xdgCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
			var path = !string.IsNullOrEmpty(xdgCache)
				? Path.Combine(xdgCache, AppDomain.CurrentDomain.FriendlyName)
				: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
					".cache", AppDomain.CurrentDomain.FriendlyName);
			Directory.CreateDirectory(path);
			return path;
		}
	}

	public string AppDataDirectory
	{
		get
		{
			var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
			var path = !string.IsNullOrEmpty(xdgData)
				? Path.Combine(xdgData, AppDomain.CurrentDomain.FriendlyName)
				: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
					".local", "share", AppDomain.CurrentDomain.FriendlyName);
			Directory.CreateDirectory(path);
			return path;
		}
	}

	public Task<Stream> OpenAppPackageFileAsync(string filename)
	{
		var filePath = ResolvePackagePath(filename);
		if (!File.Exists(filePath))
			throw new FileNotFoundException($"App package file not found: {filename}", filePath);
		return Task.FromResult<Stream>(File.OpenRead(filePath));
	}

	public Task<bool> AppPackageFileExistsAsync(string filename)
	{
		return Task.FromResult(File.Exists(ResolvePackagePath(filename)));
	}

	static string ResolvePackagePath(string filename)
	{
		var assetPath = Path.Combine(AppPackageFiles.AssetRootPath, filename);
		return File.Exists(assetPath) ? assetPath : Path.Combine(AppContext.BaseDirectory, filename);
	}
}
