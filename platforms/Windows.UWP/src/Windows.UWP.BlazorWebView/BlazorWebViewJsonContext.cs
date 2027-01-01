using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;

namespace Microsoft.Maui.Platforms.Windows.UWP.BlazorWebView;

[JsonSerializable(typeof(JsonElement[]))]
[JsonSerializable(typeof(JSCallResultType))]
[JsonSerializable(typeof(JSCallType))]
internal sealed partial class BlazorWebViewJsonContext : JsonSerializerContext;
