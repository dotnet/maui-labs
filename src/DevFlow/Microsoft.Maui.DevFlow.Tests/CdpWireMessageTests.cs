using System.Text.Json;
using Microsoft.Maui.DevFlow.Blazor;

namespace Microsoft.Maui.DevFlow.Tests;

public class CdpWireMessageTests
{
    [Fact]
    public void WithId_ReplacesCallerIdAndKeepsCommand()
    {
        var wire = CdpWireMessage.WithId(
            """{"id":1,"method":"Runtime.evaluate","params":{"expression":"6*7"}}""", 1042);

        using var doc = JsonDocument.Parse(wire);
        Assert.Equal(1042, doc.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("Runtime.evaluate", doc.RootElement.GetProperty("method").GetString());
        Assert.Equal("6*7", doc.RootElement.GetProperty("params").GetProperty("expression").GetString());
        Assert.Single(doc.RootElement.EnumerateObject(), p => p.Name == "id");
    }

    [Fact]
    public void RestoreId_MatchingReply_ReturnsReplyWithCallerId()
    {
        var reply = CdpWireMessage.RestoreId(
            """{"id":1042,"result":{"result":{"type":"number","value":42}}}""", wireId: 1042, callerId: 1);

        using var doc = JsonDocument.Parse(reply);
        Assert.Equal(1, doc.RootElement.GetProperty("id").GetInt32());
        Assert.Equal(42, doc.RootElement.GetProperty("result").GetProperty("result").GetProperty("value").GetInt32());
    }

    [Theory]
    [InlineData("\"a+b<é\"")]
    [InlineData("\"\\ud800\"")]
    public void RestoreId_StringPayload_PreservesRawJson(string value)
    {
        var payload = "{\"result\":{\"value\":" + value + "}}";
        Assert.Equal("{\"id\":7,\"result\":" + payload + "}",
            CdpWireMessage.RestoreId("{\"id\":1042,\"result\":" + payload + "}", 1042, 7));
    }

    [Fact]
    public void RestoreId_DeepPayload_PreservesRawJson()
    {
        var value = new string('[', 100) + "42" + new string(']', 100);
        Assert.Equal("{\"id\":7,\"result\":" + value + "}",
            CdpWireMessage.RestoreId("{\"id\":1042,\"result\":" + value + "}", 1042, 7));
    }

    [Theory]
    [InlineData("""{"method":"Runtime.consoleAPICalled","params":{"type":"log"}}""")]
    [InlineData("""{"id":1041,"result":{}}""")]
    [InlineData("not json")]
    public void RestoreId_EventOrOtherReply_ReturnsErrorForCaller(string message)
    {
        var reply = CdpWireMessage.RestoreId(message, wireId: 1042, callerId: 7);

        using var doc = JsonDocument.Parse(reply);
        Assert.Equal(7, doc.RootElement.GetProperty("id").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("error", out _));
        Assert.False(doc.RootElement.TryGetProperty("method", out _));
    }
}
