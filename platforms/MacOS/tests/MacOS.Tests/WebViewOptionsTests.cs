using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.MacOS.Hosting;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Microsoft.Maui.Platforms.MacOS.Platform
{
    // The app's defaults read macOS folders; these tests run on any OS with paths they control.
    public sealed partial class MacOSWebViewOptions
    {
        private static partial string? DefaultCanonicalize(string path) =>
            Directory.Exists(path) || File.Exists(path) ? Path.GetFullPath(path) : null;

        private static partial IEnumerable<string> DefaultProtectedDirectories() => SharedDirectories;
    }
}

namespace Microsoft.Maui.Platforms.MacOS.Tests
{
    public sealed class WebViewOptionsTests : IDisposable
    {
        const string Home = "/Users/me";
        static readonly string[] Protected =
        [
            "/", Home, Home + "/Library", Home + "/Library/Caches", Home + "/Library/Application Support",
            "/private/var/folders/xy/T", "/tmp",
        ];

        readonly string _temp = Path.Combine(Path.GetTempPath(), "webview-options-" + Guid.NewGuid().ToString("N"));
        readonly Dictionary<string, string> _links = new(StringComparer.Ordinal);

        public WebViewOptionsTests() => Directory.CreateDirectory(_temp);

        public void Dispose() => Directory.Delete(_temp, true);

        // Paths that "exist" are the protected folders, symbolic links in _links, and real folders under the temp folder.
        string? Canonicalize(string path)
        {
            foreach (var (link, target) in _links)
            {
                if (path == link || path.StartsWith(link + "/", StringComparison.Ordinal))
                    return Canonicalize(target + path[link.Length..]);
            }

            if (Protected.Contains(path, StringComparer.Ordinal) || path == "/Users" || path == "/private/var/folders/xy")
                return path;
            return path.StartsWith(_temp, StringComparison.Ordinal) && Directory.Exists(path) ? path : null;
        }

        MacOSWebViewOptions Create(params string[] protectedDirectories) =>
            new(Canonicalize, () => protectedDirectories.Length > 0 ? protectedDirectories : Protected);

        [PosixPathTheory]
        [InlineData("/")]
        [InlineData(Home)]
        [InlineData(Home + "/Library")]
        [InlineData(Home + "/Library/Caches")]
        [InlineData(Home + "/Library/Caches/")]
        [InlineData(Home + "/Library/Application Support")]
        [InlineData("/private/var/folders/xy/T")]
        [InlineData("/tmp")]
        [InlineData("/Users")]
        [InlineData("/private")]
        [InlineData(Home + "/library/CACHES")]
        [InlineData(Home + "/Library/Caches/MyApp/..")]
        public void AddReadAccessDirectory_ProtectedFolderOrParent_Throws(string directory)
        {
            var exception = Assert.Throws<ArgumentException>(() => Create().AddReadAccessDirectory(directory));
            Assert.Contains("MyApp", exception.Message);
        }

        [PosixPathTheory]
        [InlineData("/Applications")]
        [InlineData("/Library")]
        [InlineData("/Users/Shared")]
        [InlineData("/Users")]
        [InlineData("/Volumes")]
        [InlineData("/System")]
        [InlineData("/System/Volumes/Data")]
        [InlineData("/tmp")]
        public void AddReadAccessDirectory_SharedFolderOrParent_Throws(string directory) =>
            Assert.Throws<ArgumentException>(() => new MacOSWebViewOptions().AddReadAccessDirectory(directory));

        [PosixPathTheory]
        [InlineData("/Applications/MyApp.app/Contents/web")]
        [InlineData("/Library/Application Support/MyApp/web")]
        [InlineData("/Users/Shared/MyApp/web")]
        [InlineData("/Volumes/Backup/MyApp/web")]
        public void AddReadAccessDirectory_AppFolderInsideSharedFolder_IsKept(string directory) =>
            Assert.Equal([directory], new MacOSWebViewOptions().AddReadAccessDirectory(directory).ReadAccessDirectories);

        [PosixPathTheory]
        [InlineData("")]
        [InlineData("web")]
        [InlineData("./web")]
        [InlineData("~/Library/Caches/MyApp")]
        public void AddReadAccessDirectory_RelativePath_Throws(string directory) =>
            Assert.Throws<ArgumentException>(() => Create().AddReadAccessDirectory(directory));

        [PosixPathFact]
        public void AddReadAccessDirectory_SymbolicLinkToProtectedFolder_Throws()
        {
            _links["/Applications/link"] = Home + "/Library";
            Assert.Throws<ArgumentException>(() => Create().AddReadAccessDirectory("/Applications/link"));
        }

        [PosixPathFact]
        public void AddReadAccessDirectory_MissingProtectedFolderUnderLinkedParent_Throws()
        {
            var target = Directory.CreateDirectory(Path.Combine(_temp, "private-tmp")).FullName;
            // A link name that no temporary folder starts with, so the stub never maps its own target again.
            _links["/linked-tmp"] = target;
            var options = Create("/linked-tmp/custom-tmp");
            Assert.Throws<ArgumentException>(() => options.AddReadAccessDirectory(Path.Combine(target, "custom-tmp")));
        }

        [PosixPathFact]
        public void AddReadAccessDirectory_AppFolderInsideProtectedFolders_IsKept()
        {
            _links["/var/cache-link"] = Home + "/Library/Caches";
            var options = Create()
                .AddReadAccessDirectory(Home + "/Library/Caches/MyApp/web/")
                .AddReadAccessDirectory("/var/cache-link/MyApp/other")
                .AddReadAccessDirectory("/private/var/folders/xy/T/MyApp")
                .AddReadAccessDirectory(Home + "/Library/Caches/MyApp/web");

            Assert.Equal(
                [Home + "/Library/Caches/MyApp/web", "/var/cache-link/MyApp/other", "/private/var/folders/xy/T/MyApp"],
                options.ReadAccessDirectories);
        }

        [PosixPathFact]
        public void FindReadAccessDirectory_PicksMostSpecificExistingDirectory()
        {
            var site = Directory.CreateDirectory(Path.Combine(_temp, "site")).FullName;
            var docs = Directory.CreateDirectory(Path.Combine(site, "docs")).FullName;
            var options = Create(Home).AddReadAccessDirectory(site).AddReadAccessDirectory(docs)
                .AddReadAccessDirectory(Path.Combine(_temp, "missing"));

            Assert.Equal(docs, options.FindReadAccessDirectory(Path.Combine(docs, "page.html")));
            Assert.Equal(site, options.FindReadAccessDirectory(Path.Combine(site, "page.html")));
            Assert.Equal(site, options.FindReadAccessDirectory(site));
            Assert.Null(options.FindReadAccessDirectory(site + "-sibling/page.html"));
            Assert.Null(options.FindReadAccessDirectory(Path.Combine(_temp, "missing", "page.html")));
        }

        [PosixPathFact]
        public void FindReadAccessDirectory_LinkRetargetedToProtectedFolder_IsIgnored()
        {
            var site = Directory.CreateDirectory(Path.Combine(_temp, "site")).FullName;
            var guard = Directory.CreateDirectory(Path.Combine(_temp, "guarded")).FullName;
            const string link = "/Applications/web";
            _links[link] = site;
            var options = Create(guard).AddReadAccessDirectory(link);
            Assert.Equal(site, options.FindReadAccessDirectory(Path.Combine(site, "page.html")));

            _links[link] = guard;
            Assert.Null(options.FindReadAccessDirectory(Path.Combine(guard, "page.html")));
        }

        [PosixPathFact]
        public void ConfigureMacOSWebView_CallsCompose_AndBuildFreezesOptions()
        {
            var builder = MauiApp.CreateBuilder(useDefaults: false);
            builder.ConfigureMacOSWebView(o => o.AddReadAccessDirectory("/Applications/MyApp/web"));
            builder.ConfigureMacOSWebView(o => o.AddReadAccessDirectory("/Applications/MyApp/help"));
            using var app = builder.Build();

            var options = app.Services.GetRequiredService<MacOSWebViewOptions>();
            Assert.Equal(["/Applications/MyApp/web", "/Applications/MyApp/help"], options.ReadAccessDirectories);
            Assert.Throws<InvalidOperationException>(() => options.AddReadAccessDirectory("/Applications/MyApp/more"));
            Assert.Throws<NotSupportedException>(() => ((IList<string>)options.ReadAccessDirectories).Add("/Applications/MyApp/more"));
        }

        [PosixPathFact]
        public void ConfigureMacOSWebView_OptionsRegisteredByType_Throws()
        {
            var builder = MauiApp.CreateBuilder(useDefaults: false);
            builder.Services.AddSingleton<MacOSWebViewOptions>();
            Assert.Throws<InvalidOperationException>(() => builder.ConfigureMacOSWebView(o => { }));
        }

        [PosixPathFact]
        public void ConfigureMacOSWebView_OptionsRegisteredByFactory_Throws()
        {
            var builder = MauiApp.CreateBuilder(useDefaults: false);
            builder.ConfigureMacOSWebView(o => o.AddReadAccessDirectory("/Applications/MyApp/web"));
            builder.Services.AddSingleton(_ => new MacOSWebViewOptions());
            Assert.Throws<InvalidOperationException>(() => builder.ConfigureMacOSWebView(o => { }));
        }

        [PosixPathFact]
        public void ConfigureMacOSWebView_AppRegisteredOptions_AreConfiguredAndFrozen()
        {
            var registered = new MacOSWebViewOptions();
            var builder = MauiApp.CreateBuilder(useDefaults: false);
            builder.Services.AddSingleton(registered);
            builder.ConfigureMacOSWebView(o => o.AddReadAccessDirectory("/Applications/MyApp/web"));
            using var app = builder.Build();

            Assert.Same(registered, app.Services.GetRequiredService<MacOSWebViewOptions>());
            Assert.Equal(["/Applications/MyApp/web"], registered.ReadAccessDirectories);
            Assert.Throws<InvalidOperationException>(() => registered.AddReadAccessDirectory("/Applications/MyApp/more"));
        }
    }
}
