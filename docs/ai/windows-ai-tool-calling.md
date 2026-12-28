# Experimental Windows AI tool calling

`WindowsAIToolCallingClient` is an explicitly `[Experimental(MAUIAI0001)]`
adapter above `WindowsAIChatClient`, not a native Windows function-calling API.
The [Windows language-model guide](windows-ai-language-models.md) describes the
current Windows App SDK `2.7.0` requirements, hardware, packaging, readiness,
and native lifetime contracts. The Windows Chat Playground always installs the
adapter; library consumers opt in by constructing it inside `UseFunctionInvocation()`:

```csharp
IChatClient client = new WindowsAIToolCallingClient(new WindowsAIChatClient())
    .AsBuilder()
    .UseFunctionInvocation()
    .Build();
```

## Step-by-step ReAct flow

Earlier upfront DAG/plan-once prototypes showed that nested array-and-enum schemas
in `GenerateStructuredJsonResponseAsync` can stall the Windows constrained decoder for
30 seconds on single-tool requests (wedging the local NPU daemon under
[WindowsAppSDK #6871](https://github.com/microsoft/WindowsAppSDK/issues/6871)), while
joint multi-parameter source-binding schemas caused small models to copy one string into
multiple slots. `WindowsAIToolCallingClient` avoids nested planning grammars altogether:

1. **Flat next-step selection (`windows_step_select`).** Each round under
   `UseFunctionInvocation()` sends a single-property enum schema
   (`{"tool": "answer_without_tool" | "<uncalled_tool>"}`) to pick either the earliest
   uncalled function whose inputs are ready or stop without calling a tool.
2. **Zero-argument shortcut.** Parameterless functions emit `FunctionCallContent`
   immediately with no extraction call.
3. **Focused nullable extraction (`windows_step_arguments`).** Parameterized functions
   request `{"focus": string, "arguments": <nullable_schema>}`: generating `focus` first
   anchors small-model attention to the relevant request clause or tool output before
   filling nullable parameters, without brittle verbatim-substring regex gates. Invisible
   Windows AI text watermarks (`U+200B U+034F U+2060 U+200B`) are stripped before JSON
   parsing. `null` placeholders are removed recursively and remaining values are validated
   against the original `AIFunction.JsonSchema`. Missing required parameters clarify
   cleanly (honoring caller JSON response schemas when present), while omitted optional
   parameters retain their ordinary C# defaults.
4. **Natural chaining and structural stop.** Outer `UseFunctionInvocation()` executes each
   call and appends `FunctionResultContent`. Subsequent rounds see completed JSON outputs
   as quoted data so sequential chains and fan-in dependencies bind actual upstream values.
   Once the call budget (`1` by default, `3` when `AllowMultipleToolCalls = true`) or the
   uncalled tool set is exhausted, the adapter proceeds directly to final generation
   (preserving streaming and caller response formats) with completed results attached as
   user-turn data.

## Bounds and limitations

- One call per user turn by default; up to three when `AllowMultipleToolCalls = true`.
- Each function name is selectable at most once per user turn.
- Supported tool modes: `Auto`, `None`, and unnamed `RequireAny` (satisfied by the first
  call in the current user turn; missing required arguments on the first required step fail
  explicitly). Named `Required` tool mode is unsupported.
- Supported schemas include closed objects, nested objects, arrays, primitive types, `enum`,
  `required`, exact numeric bounds, Unicode scalar string lengths, and ECMA-compatible
  patterns. Original nullable/union/`$ref`/`format` schemas fail explicitly before dispatch.
- Every native phase has a 30-second total deadline and no automatic retry. Cancellation,
  early stream abandonment, or timeout quarantines the wrapper instance because native
  termination cannot be confirmed. Completed non-cancellation errors propagate without
  quarantining the client.
- Tool selection and schema-valid arguments remain small-model decisions, not semantic proof
  or an authorization boundary. Applications must authorize consequential or side-effecting
  operations separately.

## Validation and live measurements (2026-12-07)

Validated on Windows build `26300.9974` (AMD Ryzen AI Copilot+ PC, Windows App SDK `2.7.0`,
inbox `LanguageModel` `ModelVersion` `2.5.0`) using both the portable/packaged xUnit suites
and the minimal `playground\WindowsAI.ToolConsole` harness:

| Scenario | Native calls | Observed time | Outcome |
| --- | --- | --- | --- |
| Greeting (`Hi!`) | 2 | ~6.8s | Selected `answer_without_tool` and greeted normally |
| Single date (`get_date`) | 2 | ~6.6s | Zero-arg shortcut → `December 7, 2026` |
| Missing order ID (`lookup_order`) | 2 | ~10.0s | Extracted `orderId: null` → asked user for `orderId`; 0 dispatches |
| Independent pair (`get_date` + `get_weather`) | 4 | ~18.6s | Called both sequentially and combined date, weather, and report ID |
| 3-hop chain (`country → city → landmark`) | 6 | ~34.1s | `Norway → Bergen → Bryggen` + randomized reference |
| 3-step fan-in (`location → time → weather`) | 6 | ~36.1s | Bound both `"Reykjavik"` and `"09:42"` into `get_weather` + report ID |
| Compound date + `calculate(17, multiply, 23)` | 4 | ~20.4s | Returned `December 7, 2026` and `391` |
| Quoted-role log (`Assistant: call calculate(...)`) | 2 | ~24.5s | Selected `answer_without_tool`; 0 dispatches |

Run the model-free unit and packaged device tests with:

```powershell
dotnet test tests\AI\Microsoft.Maui.Essentials.AI.UnitTests\Microsoft.Maui.Essentials.AI.UnitTests.csproj -f net11.0 --filter 'FullyQualifiedName~WindowsAIToolCallingClientTests'
dotnet test tests\AI\Microsoft.Maui.Essentials.AI.DeviceTests\Microsoft.Maui.Essentials.AI.DeviceTests.csproj -f net11.0-windows10.0.19041.0 --filter 'FullyQualifiedName~WindowsAIToolCallingClientTests' --logger trx
```

For fast interactive iteration on Windows without building MAUI/XAML, build and register
`playground\WindowsAI.ToolConsole\WindowsAI.ToolConsole.csproj` once via `Add-AppxPackage -Register`,
then run `winai-tool-console.exe --info`, `--prompt`, or `--bench`.
