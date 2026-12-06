using System.Text;
using Android.Util;
using LiteRtLm.CApi;

namespace LiteRtLm.AndroidProbe;

// adb shell am start -n com.microsoft.maui.ai.litertlmcapi/.MainActivity
//   --es model <file in files/models> --es embed <file in files/embedding-models> --es backend cpu|gpu|default --es scenarios hello,stream
[Activity(Label = "LiteRT-LM C API probe", MainLauncher = true, Name = "com.microsoft.maui.ai.litertlmcapi.MainActivity")]
public class MainActivity : Activity
{
	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		var text = new TextView(this) { TextSize = 12 };
		var scroll = new ScrollView(this);
		scroll.AddView(text);
		SetContentView(scroll);

		var files = FilesDir!.AbsolutePath;
		var model = Path.Combine(files, "models", Intent?.GetStringExtra("model") ?? "Qwen3.5-0.8B.litertlm");
		var embedName = Intent?.GetStringExtra("embed") ?? "embeddinggemma-2-text-270m.litertlm";
		var embed = embedName == "-" ? null : Path.Combine(files, "embedding-models", embedName);
		var backend = Enum.TryParse<LiteRtLmBackend>(Intent?.GetStringExtra("backend"), true, out var b) ? b : LiteRtLmBackend.Default;
		var scenarios = Intent?.GetStringExtra("scenarios")?.Split(',') ?? Scenarios.All;
		var writer = new LogWriter(line => RunOnUiThread(() => text.Append(line + "\n")));

		Task.Run(async () =>
		{
			writer.WriteLine($"START backend={backend} model={Path.GetFileName(model)} scenarios={string.Join(',', scenarios)}");
			try
			{
				await Scenarios.RunAsync(model, embed, backend, scenarios, writer);
				writer.WriteLine("DONE");
			}
			catch (Exception e)
			{
				writer.WriteLine($"FAILED {e}");
			}
		});
	}

	private sealed class LogWriter(Action<string> onLine) : TextWriter
	{
		private readonly StringBuilder _line = new();
		public override Encoding Encoding => Encoding.UTF8;

		public override void Write(char value)
		{
			lock (_line)
			{
				if (value != '\n')
				{
					_line.Append(value);
					return;
				}
				var line = _line.ToString();
				_line.Clear();
				Log.Info("LiteRtLmProbe", line);
				onLine(line);
			}
		}
	}
}
