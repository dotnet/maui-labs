using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Microsoft.Maui.Cli.DevFlow.Broker;

/// <summary>
/// Represents a registered agent in the broker.
/// </summary>
public record AgentRegistration
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("project")]
    public string Project { get; init; } = "";

    [JsonPropertyName("tfm")]
    public string Tfm { get; init; } = "";

    [JsonPropertyName("platform")]
    public string Platform { get; init; } = "";

    [JsonPropertyName("appName")]
    public string AppName { get; init; } = "";

    /// <summary>
    /// The app framework hosting the agent: <c>"maui"</c> or <c>"native"</c>.
    /// Null for agents built before the field was introduced.
    /// </summary>
    [JsonPropertyName("framework")]
    public string? Framework { get; init; }

    /// <summary>
    /// The UI framework the agent walks: <c>"maui-controls"</c>, <c>"android-views"</c>,
    /// <c>"uikit"</c>, <c>"appkit"</c>, <c>"gtk"</c> or <c>"wpf"</c>.
    /// </summary>
    [JsonPropertyName("uiFramework")]
    public string? UiFramework { get; init; }

    [JsonPropertyName("port")]
    public int Port { get; init; }

    [JsonPropertyName("version")]
    public string? Version { get; init; }

    [JsonPropertyName("sessionId")]
    public string? SessionId { get; init; }

    [JsonPropertyName("processId")]
    public int? ProcessId { get; init; }

    /// <summary>
    /// UDID of the physical iOS device for agents bridged over USB by the broker; null otherwise.
    /// </summary>
    [JsonPropertyName("deviceId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeviceId { get; init; }

    [JsonPropertyName("connectedAt")]
    public DateTime ConnectedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Computes the agent ID from project path and TFM.
    /// </summary>
    public static string ComputeId(string project, string tfm)
    {
        var input = $"{project}|{tfm}";
        return ComputeId(input);
    }

    /// <summary>
    /// Computes a process-specific agent ID while preserving the project/framework identity
    /// for agents that do not report a process ID.
    /// </summary>
    public static string ComputeId(string project, string tfm, string? sessionId, int? processId)
    {
        if (processId is not > 0)
            return ComputeId(project, tfm);

        var input = $"{project}|{tfm}|{sessionId ?? ""}|{processId.Value}";
        return ComputeId(input);
    }

    /// <summary>
    /// Adds the physical device to the identity so the same build on two devices (whose process IDs
    /// can match) gets distinct IDs. Without a device ID the result is unchanged.
    /// </summary>
    public static string ComputeId(string project, string tfm, string? sessionId, int? processId, string? deviceId)
        => string.IsNullOrEmpty(deviceId)
            ? ComputeId(project, tfm, sessionId, processId)
            : ComputeId($"{project}|{tfm}|{sessionId ?? ""}|{processId}|{deviceId}");

    private static string ComputeId(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }
}

/// <summary>
/// Broker state file written to ~/.mauidevflow/broker.json
/// </summary>
public record BrokerState
{
    [JsonPropertyName("pid")]
    public int Pid { get; init; }

    [JsonPropertyName("port")]
    public int Port { get; init; }

    [JsonPropertyName("startedAt")]
    public DateTime StartedAt { get; init; }

    /// <summary>
    /// Unguessable token that lets a LOCAL host shell (canvas, VS Code) embed the broker inspector
    /// in an iframe: requests carrying <c>?embed={token}</c> get relaxed anti-framing headers. Only
    /// local processes can read this file, so a remote clickjacking page cannot obtain the token and
    /// is still served <c>X-Frame-Options: DENY</c>.
    /// </summary>
    [JsonPropertyName("embedToken")]
    public string? EmbedToken { get; init; }
}

internal record RegistrationMessage
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "";

    [JsonPropertyName("project")]
    public string Project { get; init; } = "";

    [JsonPropertyName("tfm")]
    public string Tfm { get; init; } = "";

    [JsonPropertyName("platform")]
    public string Platform { get; init; } = "";

    [JsonPropertyName("appName")]
    public string AppName { get; init; } = "";

    [JsonPropertyName("framework")]
    public string? Framework { get; init; }

    [JsonPropertyName("uiFramework")]
    public string? UiFramework { get; init; }

    [JsonPropertyName("currentPort")]
    public int? CurrentPort { get; init; }

    [JsonPropertyName("version")]
    public string? Version { get; init; }

    [JsonPropertyName("sessionId")]
    public string? SessionId { get; init; }

    [JsonPropertyName("processId")]
    public int? ProcessId { get; init; }

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; init; }
}
