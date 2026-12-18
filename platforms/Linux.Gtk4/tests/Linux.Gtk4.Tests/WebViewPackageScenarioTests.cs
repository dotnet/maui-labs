namespace Microsoft.Maui.Platforms.Linux.Gtk4.Tests;

// Each browser scenario runs in its own CI testhost; WebKitGTK processes can outlive a disposed view.
[Collection("GTK runtime")]
public sealed class WebViewPackageNavigationTests
{
	[GtkRuntimeFact]
	public void RelativeMauiAsset_LoadsPageStylesheetAndFragment() =>
		WebViewPackageTests.RelativeMauiAsset_LoadsPageStylesheetAndFragment();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageHtmlBaseTests
{
	[GtkRuntimeFact]
	public void RelativeHtmlBase_LoadsPackagedStylesheetAndPreservesSuffix() =>
		WebViewPackageTests.RelativeHtmlBase_LoadsPackagedStylesheetAndPreservesSuffix();
}

[Collection("GTK runtime")]
public sealed class WebViewPackagePathTests
{
	[GtkRuntimeFact]
	public void RejectedPaths_NeverNavigateToFilesOutsidePackage() =>
		WebViewPackageTests.RejectedPaths_NeverNavigateToFilesOutsidePackage();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageExplicitFileTests
{
	[GtkRuntimeFact]
	public void ExplicitOutsideFileUrlAndHtmlBase_StillLoad() =>
		WebViewPackageTests.ExplicitOutsideFileUrlAndHtmlBase_StillLoad();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageAssemblyIsolationTests
{
	[GtkRuntimeFact]
	public void PackagedPage_CannotReadManagedAssemblyBesideAssets() =>
		WebViewPackageTests.PackagedPage_CannotReadManagedAssemblyBesideAssets();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageOpaqueHtmlTests
{
	[GtkRuntimeFact]
	public void HtmlWithoutBase_HasOpaqueOriginAndCannotReadPackage() =>
		WebViewPackageTests.HtmlWithoutBase_HasOpaqueOriginAndCannotReadPackage();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageRemoteOriginTests
{
	[GtkRuntimeFact]
	public void RemoteOrigin_CannotLoadPackageScriptsDataImagesOrNavigateToPackage() =>
		WebViewPackageTests.RemoteOrigin_CannotLoadPackageScriptsDataImagesOrNavigateToPackage();
}

[Collection("GTK runtime")]
public sealed class WebViewPackageStylesheetIsolationTests
{
	[GtkRuntimeFact]
	public void PackagedPage_CannotReadOutsideStylesheets() =>
		WebViewPackageTests.PackagedPage_CannotReadOutsideStylesheets();
}
